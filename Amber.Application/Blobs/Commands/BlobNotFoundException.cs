namespace Amber.Application.Blobs.Commands;

/// <summary>The user has no such blob, or it's still uploading (404).</summary>
public class BlobNotFoundException : Exception
{
    public BlobNotFoundException() { }

    public BlobNotFoundException(string? message)
        : base(message) { }

    public BlobNotFoundException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
