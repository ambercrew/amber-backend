namespace Amber.Application.Blobs.Commands.StartBlobUpload;

/// <summary>The blob is over the size limit (413).</summary>
public class BlobTooLargeException : Exception
{
    public BlobTooLargeException() { }

    public BlobTooLargeException(string? message)
        : base(message) { }

    public BlobTooLargeException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
