namespace Amber.Domain.Users.Configurations;

public class UserSessionConfiguration
{
    /// <summary>How long a session lasts without being refreshed.</summary>
    public int RefreshTokenExpiryInDays { get; init; }

    public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(RefreshTokenExpiryInDays);
}
