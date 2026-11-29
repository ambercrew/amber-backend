using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Amber.Domain.Common;

namespace Amber.Domain.Users.ValueObjects;

/// <summary>
/// An opaque refresh token, <c>{sessionId}.{secret}</c>. The session id finds the token family
/// without a lookup by hash; only the secret's hash is ever stored.
/// </summary>
public class RefreshToken : ValueObject
{
    private const int SecretSizeInBytes = 32;

    public UserSessionId SessionId { get; }
    public string Secret { get; }

    private RefreshToken(UserSessionId sessionId, string secret)
    {
        SessionId = sessionId;
        Secret = secret;
    }

    public static RefreshToken Generate(UserSessionId sessionId) =>
        new(sessionId, Base64UrlEncode(RandomNumberGenerator.GetBytes(SecretSizeInBytes)));

    public static bool TryParse(string? value, [NotNullWhen(true)] out RefreshToken? token)
    {
        token = null;
        var separator = value?.IndexOf('.') ?? -1;
        if (
            separator <= 0
            || !Guid.TryParseExact(value![..separator], "N", out var sessionId)
            || separator == value.Length - 1
        )
        {
            return false;
        }

        token = new RefreshToken(new(sessionId), value[(separator + 1)..]);
        return true;
    }

    /// <summary>SHA-256 is enough: the secret is random, so there's nothing to brute-force.</summary>
    public string Hash() =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Secret)));

    public override string ToString() => $"{SessionId.Value:N}.{Secret}";

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return SessionId;
        yield return Secret;
    }
}
