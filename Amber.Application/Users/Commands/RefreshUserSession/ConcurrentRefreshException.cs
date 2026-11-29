namespace Amber.Application.Users.Commands.RefreshUserSession;

/// <summary>
/// Another refresh of the same token rotated the session first. The client may retry, since the
/// token it presented is still accepted during the retry grace period.
/// </summary>
public class ConcurrentRefreshException()
    : Exception("The session was refreshed by another request, please retry.");
