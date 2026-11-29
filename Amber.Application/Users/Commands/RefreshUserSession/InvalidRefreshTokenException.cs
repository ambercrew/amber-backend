namespace Amber.Application.Users.Commands.RefreshUserSession;

public class InvalidRefreshTokenException()
    : Exception("The session has expired or was revoked, please sign-in again.");
