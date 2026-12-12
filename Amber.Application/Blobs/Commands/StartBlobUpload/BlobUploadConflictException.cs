namespace Amber.Application.Blobs.Commands.StartBlobUpload;

/// <summary>An upload of the same hash is pending with a different size (409).</summary>
public class BlobUploadConflictException : Exception
{
    public BlobUploadConflictException() { }

    public BlobUploadConflictException(string? message)
        : base(message) { }

    public BlobUploadConflictException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
