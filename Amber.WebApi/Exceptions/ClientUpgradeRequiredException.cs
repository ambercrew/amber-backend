namespace Amber.WebApi.Exceptions;

/// <summary>The client is too old to use the API and must be updated.</summary>
public class ClientUpgradeRequiredException : Exception
{
    public ClientUpgradeRequiredException() { }

    public ClientUpgradeRequiredException(string? message)
        : base(message) { }

    public ClientUpgradeRequiredException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
