using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Blobs.Entities;

/// <summary>
/// A file a user keeps in object storage (a PDF, an image), named by its content's
/// <see cref="BlobHash"/>. It's pending while its multipart upload runs and ready once
/// completed. A delete is final: undoing one is up to the app, which has its own trash.
/// </summary>
public class UserBlob
{
    // Private parameterless constructor for EF Core
#pragma warning disable CS8618
    private UserBlob() { }
#pragma warning restore CS8618

    private UserBlob(
        BlobId id,
        UserId userId,
        BlobHash hash,
        long sizeInBytes,
        string uploadId,
        DateTime now
    )
    {
        Id = id;
        UserId = userId;
        Hash = hash;
        SizeInBytes = sizeInBytes;
        UploadId = uploadId;
        UploadUrlsIssuedAt = now;
    }

    public BlobId Id { get; init; }
    public UserId UserId { get; init; }
    public BlobHash Hash { get; init; }
    public long SizeInBytes { get; init; }

    /// <summary>The object storage multipart upload, until the upload completes.</summary>
    public string? UploadId { get; private set; }

    /// <summary>
    /// When upload URLs were last handed out, at the start or a resume. A pending upload expires
    /// relative to this, so a resumed upload isn't aborted under the client.
    /// </summary>
    public DateTime UploadUrlsIssuedAt { get; private set; }

    public DateTime? CompletedAt { get; private set; }

    public bool IsPending => CompletedAt is null;

    public BlobStorageKey StorageKey => BlobStorageKey.For(UserId, Id);

    /// <param name="id">Generated up front, as the upload is started at its <see cref="BlobStorageKey"/>.</param>
    public static UserBlob StartUpload(
        BlobId id,
        UserId userId,
        BlobHash hash,
        long sizeInBytes,
        string uploadId,
        DateTime now
    ) => new(id, userId, hash, sizeInBytes, uploadId, now);

    /// <summary>
    /// The size of each part it's uploaded in, in order: all <paramref name="partSizeInBytes"/> but
    /// the last, which holds the rest.
    /// </summary>
    public IReadOnlyList<long> GetPartSizes(long partSizeInBytes)
    {
        var sizes = new List<long>();
        for (var left = SizeInBytes; left > 0; left -= partSizeInBytes)
        {
            sizes.Add(Math.Min(partSizeInBytes, left));
        }

        return sizes;
    }

    /// <summary>Records that fresh upload URLs were handed out for this pending upload.</summary>
    public void Resume(DateTime now)
    {
        UploadUrlsIssuedAt = now;
    }

    public void Complete(DateTime now)
    {
        CompletedAt ??= now;
        UploadId = null;
    }
}
