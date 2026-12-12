namespace Amber.Application.Blobs.Services;

/// <summary>
/// Object storage failed a request it should have served (503). The message is shown to the client,
/// so storage details go in the inner exception, which is only logged.
/// </summary>
public class BlobStorageUnavailableException : Exception
{
    public BlobStorageUnavailableException() { }

    public BlobStorageUnavailableException(string? message)
        : base(message) { }

    public BlobStorageUnavailableException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
