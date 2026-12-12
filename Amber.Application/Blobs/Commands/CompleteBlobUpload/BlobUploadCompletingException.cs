namespace Amber.Application.Blobs.Commands.CompleteBlobUpload;

/// <summary>Another request is completing this upload in storage right now; retry shortly (409).</summary>
public class BlobUploadCompletingException : Exception
{
    public BlobUploadCompletingException() { }

    public BlobUploadCompletingException(string? message)
        : base(message) { }

    public BlobUploadCompletingException(string? message, Exception? innerException)
        : base(message, innerException) { }
}
