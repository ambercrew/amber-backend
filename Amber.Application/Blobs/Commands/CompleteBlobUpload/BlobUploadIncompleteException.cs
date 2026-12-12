namespace Amber.Application.Blobs.Commands.CompleteBlobUpload;

/// <summary>Parts are missing or the wrong size, so the upload can't complete yet (409).</summary>
public class BlobUploadIncompleteException : Exception
{
    public BlobUploadIncompleteException() { }

    public BlobUploadIncompleteException(string? message)
        : base(message) { }

    public BlobUploadIncompleteException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
