using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Tests.Blobs.Entities;

[TestClass]
public class UserBlobTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    private static UserBlob CreatePendingBlob(BlobId? id = null, UserId? userId = null) =>
        UserBlob.StartUpload(
            id ?? BlobId.New(),
            userId ?? UserId.New(),
            new BlobHash(new string('a', BlobHash.Length)),
            100,
            "upload-1",
            Now
        );

    [TestMethod]
    public void StartUpload_ValidInput_IsPendingWithUploadId()
    {
        // Act

        var blob = CreatePendingBlob();

        // Assert

        blob.IsPending.Should().BeTrue();
        blob.UploadId.Should().Be("upload-1");
        blob.UploadUrlsIssuedAt.Should().Be(Now);
    }

    [TestMethod]
    public void Resume_PendingBlob_MovesUploadUrlsIssuedAt()
    {
        // Arrange

        var blob = CreatePendingBlob();

        // Act

        blob.Resume(Now.AddHours(5));

        // Assert

        blob.UploadUrlsIssuedAt.Should().Be(Now.AddHours(5));
        blob.IsPending.Should().BeTrue();
    }

    [TestMethod]
    public void StorageKey_AnyBlob_IsUnderUsersPrefix()
    {
        // Arrange

        var userId = UserId.New();
        var id = BlobId.New();

        // Act

        var blob = CreatePendingBlob(id, userId);

        // Assert

        blob.StorageKey.Value.Should().Be($"u/{userId}/{id}");
        blob.StorageKey.Value.Should().StartWith(BlobStorageKey.PrefixFor(userId));
    }

    [TestMethod]
    public void Complete_PendingBlob_IsNotPendingAndHasNoUploadId()
    {
        // Arrange

        var blob = CreatePendingBlob();

        // Act

        blob.Complete(Now.AddMinutes(1));

        // Assert

        blob.IsPending.Should().BeFalse();
        blob.UploadId.Should().BeNull();
        blob.CompletedAt.Should().Be(Now.AddMinutes(1));
    }

    [TestMethod]
    [DataRow(30L, new long[] { 30, 30, 30, 10 })]
    [DataRow(50L, new long[] { 50, 50 })]
    [DataRow(100L, new long[] { 100 })]
    [DataRow(101L, new long[] { 100 })]
    public void GetPartSizes_BlobOf100Bytes_SplitsItWithRestInLastPart(
        long partSizeInBytes,
        long[] expected
    )
    {
        // Act

        var actual = CreatePendingBlob().GetPartSizes(partSizeInBytes);

        // Assert

        actual.Should().Equal(expected);
    }
}
