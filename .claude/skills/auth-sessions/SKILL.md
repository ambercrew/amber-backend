---
name: auth-sessions
description: >
    How sign-in, access tokens, refresh-token sessions and sign-out work in the backend, and how to
    change them safely. Use when touching `AuthController`, `JwtTokenService`, `JwtAuthEvents`,
    `UserSession`, `RefreshToken`, `IUserSessionRepository`, `IUserSignOutService`, the
    `StartUserSession`/`RefreshUserSession`/`RevokeUserSession` commands, password changes, email
    verification's token reissue, the auth rate-limiting policies or the
    `X-Supports-Refresh-Tokens` header. Not for sync (`cloud-sync`).
---

# Auth and sessions

## Model

A sign-in (password, sign-up or Google) starts a `UserSession` (`Amber.Domain/Users/Entities/`),
which is one refresh-token family, and returns:

- **An access token** (JWT, `Jwt:AccessTokenExpiryInMinutes`, 15) from `JwtTokenService`, with
  claims `NameIdentifier` (user id), `Name` (username), `session_id`, `issued_at`, and the
  `VerifiedUser` role once the email is verified.
- **A refresh token**, `RefreshToken`: opaque `{sessionId:N}.{secret}`. Only the SHA-256 of the
  current and the previous secret are stored (`RefreshTokenHash`, `PreviousRefreshTokenHash`); the
  plain token is never stored or logged.

A session expires after `UserSessions:RefreshTokenExpiryInDays` idle, since every refresh slides
`ExpiresAt`. `StartUserSessionCommandHandler` deletes a user's inactive sessions on each sign-in,
which bounds their rows without a cleanup job.

## Every request

`JwtAuthEvents.TokenValidated` checks each token with one primary-key lookup
(`IUserSessionRepository.GetAuthStateIfExistsAsync`, the session joined to its user). It rejects a
token without a `session_id` (how old clients' 60-day tokens fail), one whose session is gone or
belongs to another user, one whose session is revoked, and one issued before the user's
`SignOutDate`. So ending a session ends its access tokens at once, not after 15 minutes.

## Refresh (`POST api/v1/auth/refresh`)

`RefreshUserSessionCommandHandler` → `UserSession.TryRotate`:

- The current token rotates: it becomes the previous one, and a new token is issued.
- The **previous** token within `UserSession.RetryGracePeriod` (1 minute) of the rotation is a
  retry whose response was lost: it gets a new token, without moving `RotatedAt`, so retries can't
  keep it alive.
- **Any other token** is reuse, so the session is revoked (401 `InvalidRefreshTokenException`).
- A session started before the user's `SignOutDate` is revoked on sight.
- Two refreshes racing on one token: `RefreshTokenHash` and `RevokedAt` are concurrency tokens, so
  the loser's `TrySaveRotationAsync` fails, saves nothing, and returns 409 (`ConcurrentRefreshException`).

## Ending sessions

- **Sign-out** revokes the caller's session (`RevokeUserSessionCommand`).
- **Sign-out-all and a password change** go through `IUserSignOutService.SignOutEverywhereAsync`,
  which moves `SignOutDate` and revokes every session **in one save**, together with the user's
  other pending changes (the new password), so none commits without the rest.

## Rules for changing it

- **Ending sessions goes through `SignOutEverywhereAsync`** (or revokes one session). Never move
  `SignOutDate` or revoke sessions in separate saves.
- **A revoke is saved with `SaveChangesReapplyingOnConflictAsync`**, which reloads a session a
  concurrent refresh changed and revokes it again. That re-revoke, not the timestamp, is what
  reliably ends the token a racing refresh issued, since API instances' clocks drift. A rotation
  saves with `TrySaveRotationAsync`, which gives up instead.
- **A token minted for an existing session** (refresh, verify-email) is stamped with a time from
  before the session was last checked, never after, so a sign-out racing the request still ends it.
  Verify-email passes the presented token's `GetSignedInTokenIssuedAt()`; refresh passes the
  handler's `IssuedAt`.
- **New sign-in endpoints** call `EnsureClientSupportsRefreshTokens()`: without the
  `X-Supports-Refresh-Tokens` header they return 426 (`ClientUpgradeRequiredException`), so old
  clients are told to update instead of being signed out every 15 minutes.
- **Rate limiting:** `AuthController` uses the strict `AuthRateLimitingPolicyName`; refresh, which
  every signed-in device calls routinely, overrides it with the looser
  `SessionRateLimitingPolicyName`. Their limits are in `appsettings.json`.
- **Never trust ids from the body:** the user and session always come from the validated token
  (`GetSignedInUserId()`, `GetSignedInSessionId()`).

## Testing

`UserSessionTests` cover rotation, retry and reuse in the domain. `UserSessionRepositoryTests`
cover the concurrency tokens with a real (SQLite) context. The `AuthSession*IntegrationTests`
cover the HTTP flow, including races between refresh and sign-out.
