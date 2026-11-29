using System.Globalization;
using System.Security.Claims;
using Amber.Domain.Users.Repositories;
using Amber.Domain.Users.ValueObjects;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Amber.WebApi.Users;

/// <summary>
/// Rejects a token whose session was revoked or no longer exists, one issued before the user's
/// sign-out date, and one without a session, which only the long-lived tokens of old clients lack.
/// All of it is checked with a single primary-key lookup of the session joined to its user.
/// </summary>
public class JwtAuthEvents(
    IUserSessionRepository userSessionRepository,
    ILogger<JwtAuthEvents> logger
) : JwtBearerEvents
{
    public override async Task TokenValidated(TokenValidatedContext context)
    {
        var usernameValue = GetClaim(context, ClaimTypes.Name);

        if (string.IsNullOrEmpty(usernameValue))
        {
            Reject(context, "No username is in the token!");
            return;
        }

        var issuedAtValue = GetClaim(context, JwtTokenService.IssuedAtClaimType);

        if (
            string.IsNullOrEmpty(issuedAtValue)
            || !DateTime.TryParse(
                issuedAtValue,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var issuedAt
            )
        )
        {
            Reject(context, "The issued datetime is null!");
            return;
        }

        if (
            !Guid.TryParse(GetClaim(context, JwtTokenService.SessionIdClaimType), out var sessionId)
        )
        {
            Reject(context, "Rejecting a token without a session.");
            return;
        }

        var state = await userSessionRepository.GetAuthStateIfExistsAsync(
            new UserSessionId(sessionId)
        );

        // The username check also covers a deleted user, whose sessions cascade away.
        if (state is null || state.Username != usernameValue)
        {
            Reject(context, "Rejecting a token whose session doesn't exist for its user.");
            return;
        }

        if (state.RevokedAt is not null)
        {
            Reject(context, "Rejecting a token of a revoked session.");
            return;
        }

        if (state.SignOutDate > issuedAt)
        {
            Reject(context, "Rejecting the token since the user signed-out after issuing it!");
        }
    }

    public override Task Challenge(JwtBearerChallengeContext context)
    {
        logger.LogInformation(
            "The user is trying to access an authorized endpoint ({endpoint}) while the user is not authenticated!",
            context.Request.Path
        );
        context.HandleResponse();
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    private static string? GetClaim(TokenValidatedContext context, string type) =>
        context.Principal?.Claims?.FirstOrDefault(x => x.Type == type)?.Value;

    private void Reject(TokenValidatedContext context, string reason)
    {
        logger.LogInformation("{Reason}", reason);
        context.Fail("Invalid token.");
    }
}
