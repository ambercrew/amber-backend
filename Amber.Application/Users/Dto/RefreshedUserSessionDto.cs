namespace Amber.Application.Users.Dto;

/// <param name="IssuedAt">
/// When the new access token counts as issued: before the rotation was saved, so a sign-out that
/// commits after the rotation still has a later sign-out date and ends the token.
/// </param>
public record RefreshedUserSessionDto(
    UserInformationDto User,
    UserSessionDto Session,
    DateTime IssuedAt
);
