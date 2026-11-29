using System.Globalization;
using System.Security.Claims;
using Amber.Domain.Users.ValueObjects;
using Amber.WebApi.Exceptions;
using Amber.WebApi.Users;
using Microsoft.AspNetCore.Mvc;

namespace Amber.WebApi.Extensions;

public static class ControllerBaseExtensions
{
    public static Username GetSignedInUserUsername(this ControllerBase controllerBase)
    {
        var value = controllerBase
            .HttpContext.User?.Claims?.FirstOrDefault(x => x.Type == ClaimTypes.Name)
            ?.Value;
        if (string.IsNullOrEmpty(value))
            throw new UnauthorizedException("Please sign-in first.");
        return new Username(value);
    }

    public static UserId GetSignedInUserId(this ControllerBase controllerBase)
    {
        var value = controllerBase
            .HttpContext.User?.Claims?.FirstOrDefault(x => x.Type == ClaimTypes.NameIdentifier)
            ?.Value;
        if (!Guid.TryParse(value, out var userId))
            throw new UnauthorizedException("Please sign-in first.");
        return new(userId);
    }

    public static UserSessionId GetSignedInSessionId(this ControllerBase controllerBase)
    {
        var value = controllerBase
            .HttpContext.User?.Claims?.FirstOrDefault(x =>
                x.Type == JwtTokenService.SessionIdClaimType
            )
            ?.Value;
        if (!Guid.TryParse(value, out var sessionId))
            throw new UnauthorizedException("Please sign-in first.");
        return new(sessionId);
    }

    /// <summary>When the signed-in access token was issued.</summary>
    public static DateTime GetSignedInTokenIssuedAt(this ControllerBase controllerBase)
    {
        var value = controllerBase
            .HttpContext.User?.Claims?.FirstOrDefault(x =>
                x.Type == JwtTokenService.IssuedAtClaimType
            )
            ?.Value;
        if (
            !DateTime.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var issuedAt
            )
        )
            throw new UnauthorizedException("Please sign-in first.");
        return issuedAt;
    }
}
