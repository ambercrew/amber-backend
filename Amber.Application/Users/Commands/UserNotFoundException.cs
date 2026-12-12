namespace Amber.Application.Users.Commands;

/// <summary>The user doesn't exist, e.g. their account was deleted by a concurrent request (404).</summary>
public class UserNotFoundException : Exception
{
    public UserNotFoundException() { }

    public UserNotFoundException(string? message)
        : base(message) { }

    public UserNotFoundException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
