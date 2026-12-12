namespace Amber.Application.Blobs.Commands;

/// <summary>Too many uploads or downloads for now (429).</summary>
public class BlobUsageLimitExceededException : Exception
{
    public BlobUsageLimitExceededException() { }

    public BlobUsageLimitExceededException(string? message)
        : base(message) { }

    public BlobUsageLimitExceededException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
