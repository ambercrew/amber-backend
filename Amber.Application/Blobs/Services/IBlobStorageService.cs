using Amber.Application.Services;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Application.Blobs.Services;

/// <summary>
/// The S3-compatible object storage holding blob content. Clients move the bytes themselves through
/// presigned URLs, so content never passes through the API.
/// </summary>
public interface IBlobStorageService : IApplicationService
{
    /// <returns>The new multipart upload's id.</returns>
    Task<string> StartMultipartUploadAsync(
        BlobStorageKey key,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// A URL to PUT one part with. It only accepts a body of exactly <paramref name="sizeInBytes"/>,
    /// so a client can't store more than it reserved.
    /// </summary>
    Task<string> CreateUploadPartUrlAsync(
        BlobStorageKey key,
        string uploadId,
        int partNumber,
        long sizeInBytes,
        DateTime expiresAt
    );

    /// <returns>The parts uploaded so far, in order; null if the upload no longer exists.</returns>
    Task<IReadOnlyList<UploadedBlobPart>?> ListUploadedPartsIfExistsAsync(
        BlobStorageKey key,
        string uploadId,
        CancellationToken cancellationToken = default
    );

    /// <returns>False if the upload no longer exists, e.g. a concurrent request already completed it.</returns>
    Task<bool> CompleteMultipartUploadIfExistsAsync(
        BlobStorageKey key,
        string uploadId,
        IReadOnlyList<UploadedBlobPart> parts,
        CancellationToken cancellationToken = default
    );

    /// <summary>Does nothing if the upload no longer exists.</summary>
    Task AbortMultipartUploadAsync(
        BlobStorageKey key,
        string uploadId,
        CancellationToken cancellationToken = default
    );

    Task<long?> GetObjectSizeIfExistsAsync(
        BlobStorageKey key,
        CancellationToken cancellationToken = default
    );

    /// <summary>A URL serving the object as a download of bytes, never inline.</summary>
    Task<string> CreateDownloadUrlAsync(BlobStorageKey key, DateTime expiresAt);

    /// <summary>Does nothing if the object doesn't exist.</summary>
    Task DeleteObjectAsync(BlobStorageKey key, CancellationToken cancellationToken = default);

    /// <summary>Deletes every object of the user's and aborts every multipart upload of theirs.</summary>
    /// <exception cref="BlobStorageUnavailableException">Storage refused to delete some objects.</exception>
    Task DeleteAllForUserAsync(UserId userId, CancellationToken cancellationToken = default);
}

public record UploadedBlobPart(int PartNumber, long SizeInBytes, string ETag);
