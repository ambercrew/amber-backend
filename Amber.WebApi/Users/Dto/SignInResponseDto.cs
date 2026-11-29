using Amber.Application.Users.Dto;

namespace Amber.WebApi.Users.Dto;

/// <param name="Token">The short-lived access token.</param>
/// <param name="RefreshToken">Null when the endpoint keeps the client's existing refresh token.</param>
public record SignInResponseDto(UserInformationDto User, string Token, string? RefreshToken = null);
