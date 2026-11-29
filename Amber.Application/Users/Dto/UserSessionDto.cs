using Amber.Domain.Users.ValueObjects;

namespace Amber.Application.Users.Dto;

/// <param name="RefreshToken">The plain token; only its hash is stored, so it's never seen again.</param>
public record UserSessionDto(UserSessionId SessionId, string RefreshToken);
