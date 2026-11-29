using System.Diagnostics.CodeAnalysis;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Users.Entities;

/// <summary>
/// A signed-in device, which is one refresh token family. Only the hashes of the current refresh
/// token and the one it replaced are kept, so presenting any older token is a reuse and revokes
/// the whole session.
/// </summary>
public class UserSession
{
    /// <summary>
    /// How long after a rotation the replaced token is still accepted, so a client whose refresh
    /// response was lost can retry instead of being signed out.
    /// </summary>
    public static readonly TimeSpan RetryGracePeriod = TimeSpan.FromMinutes(1);

    // Private parameterless constructor for EF Core
#pragma warning disable CS8618, CS9264
    private UserSession() { }
#pragma warning restore CS8618, CS9264

    private UserSession(
        UserSessionId id,
        UserId userId,
        DateTime now,
        TimeSpan lifetime,
        string tokenHash
    )
    {
        Id = id;
        UserId = userId;
        CreatedAt = now;
        RotatedAt = now;
        ExpiresAt = now + lifetime;
        RefreshTokenHash = tokenHash;
    }

    public UserSessionId Id { get; init; }
    public UserId UserId { get; init; }
    public DateTime CreatedAt { get; init; }

    public string RefreshTokenHash { get; private set; }
    public string? PreviousRefreshTokenHash { get; private set; }
    public DateTime RotatedAt { get; private set; }

    /// <summary>Slides forward on every refresh, so only an idle session expires.</summary>
    public DateTime ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }

    public static (UserSession Session, RefreshToken Token) Start(
        UserId userId,
        DateTime now,
        TimeSpan lifetime
    )
    {
        var token = RefreshToken.Generate(UserSessionId.New());
        return (new UserSession(token.SessionId, userId, now, lifetime, token.Hash()), token);
    }

    public bool IsActive(DateTime now) => RevokedAt is null && now < ExpiresAt;

    /// <summary>
    /// Swaps <paramref name="presented" /> for a new refresh token. Presenting a token that was
    /// already replaced (outside <see cref="RetryGracePeriod" />) revokes the session.
    /// </summary>
    public bool TryRotate(
        RefreshToken presented,
        DateTime now,
        TimeSpan lifetime,
        [NotNullWhen(true)] out RefreshToken? newToken
    )
    {
        newToken = null;
        if (presented.SessionId != Id || !IsActive(now))
        {
            return false;
        }

        var presentedHash = presented.Hash();
        if (presentedHash == RefreshTokenHash)
        {
            PreviousRefreshTokenHash = RefreshTokenHash;
            RotatedAt = now;
        }
        // A retry of the last rotation: the token it issued never arrived, so it's replaced.
        // RotatedAt stays, so retries can't keep the replaced token alive.
        else if (presentedHash != PreviousRefreshTokenHash || now - RotatedAt > RetryGracePeriod)
        {
            Revoke(now);
            return false;
        }

        newToken = RefreshToken.Generate(Id);
        RefreshTokenHash = newToken.Hash();
        ExpiresAt = now + lifetime;
        return true;
    }

    public void Revoke(DateTime now)
    {
        RevokedAt ??= now;
    }
}
