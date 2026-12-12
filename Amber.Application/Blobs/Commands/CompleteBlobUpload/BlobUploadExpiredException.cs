namespace Amber.Application.Blobs.Commands.CompleteBlobUpload;

/// <summary>The upload is gone and must be started again (410).</summary>
public class BlobUploadExpiredException : Exception
{
    public BlobUploadExpiredException() { }

    public BlobUploadExpiredException(string? message)
        : base(message) { }

    public BlobUploadExpiredException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
