using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;

namespace Amber.TestUtils.Blobs;

public static class BlobTestUtils
{
    /// <summary>A valid hash made of <paramref name="digit"/>, so tests can tell blobs apart.</summary>
    public static BlobHash Hash(char digit = 'a') => new(new string(digit, BlobHash.Length));

    public static UserBlob CreatePendingBlob(
        UserId userId,
        BlobHash? hash = null,
        long sizeInBytes = 100,
        string uploadId = "upload-1",
        DateTime? startedAt = null
    ) =>
        UserBlob.StartUpload(
            BlobId.New(),
            userId,
            hash ?? Hash(),
            sizeInBytes,
            uploadId,
            startedAt ?? DateTime.UtcNow
        );

    public static UserBlob CreateReadyBlob(
        UserId userId,
        BlobHash? hash = null,
        long sizeInBytes = 100,
        DateTime? startedAt = null
    )
    {
        var blob = CreatePendingBlob(userId, hash, sizeInBytes, startedAt: startedAt);
        blob.Complete(startedAt ?? DateTime.UtcNow);
        return blob;
    }
}
