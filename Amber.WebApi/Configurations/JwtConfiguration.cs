namespace Amber.WebApi.Configurations;

public class JwtConfiguration
{
    public string SecretKey { get; init; } = null!;
    public string Issuer { get; init; } = null!;
    public string Audience { get; init; } = null!;

    /// <summary>Lifetime of an access token tied to a session, which the client refreshes.</summary>
    public int AccessTokenExpiryInMinutes { get; init; }
}
