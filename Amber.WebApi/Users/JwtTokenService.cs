using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Amber.Application.Users.Dto;
using Amber.Domain.Users.ValueObjects;
using Amber.WebApi.Configurations;
using Microsoft.IdentityModel.Tokens;

namespace Amber.WebApi.Users;

public class JwtTokenService(JwtConfiguration jwtConfiguration)
{
    /// <summary>
    /// Custom claim type used to validate the token against the user's sign-out date, since
    /// the standard "iat" claim is not reliably round-tripped through the default inbound
    /// claim type mapping.
    /// </summary>
    public const string IssuedAtClaimType = "issued_at";

    /// <summary>
    /// The session an access token belongs to. Not "sid", which the inbound claim mapping would
    /// rename.
    /// </summary>
    public const string SessionIdClaimType = "session_id";

    /// <param name="issuedAt">
    /// When the token counts as issued, checked against the user's sign-out date; now by default.
    /// A token minted for an existing session passes a time from before the session was last
    /// checked, so a sign-out racing the request still ends the token.
    /// </param>
    public string CreateToken(
        UserInformationDto user,
        UserSessionId sessionId,
        DateTime? issuedAt = null
    )
    {
        IList<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(SessionIdClaimType, sessionId.ToString()),
        ];

        if (user.IsEmailVerified)
        {
            claims.Add(new Claim(ClaimTypes.Role, Constants.Roles.VerifiedUser));
        }

        // Not stamped ahead: a token issued before a sign-out must be older than its sign-out date.
        var issued = issuedAt ?? DateTime.UtcNow;
        claims.Add(new Claim(IssuedAtClaimType, issued.ToString("o")));

        var expires = issued.AddMinutes(jwtConfiguration.AccessTokenExpiryInMinutes);

        var signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtConfiguration.SecretKey)),
            SecurityAlgorithms.HmacSha256
        );

        var token = new JwtSecurityToken(
            issuer: jwtConfiguration.Issuer,
            audience: jwtConfiguration.Audience,
            claims: claims,
            expires: expires,
            signingCredentials: signingCredentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
