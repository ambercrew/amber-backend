using Amber.Application.Blobs.Commands;
using Amber.Application.Blobs.Commands.CompleteBlobUpload;
using Amber.Application.Blobs.Services;
using Amber.Domain.Blobs.ValueObjects;
using Amber.TestUtils.Blobs;
using Microsoft.EntityFrameworkCore;

namespace Amber.Application.Tests.Blobs.Commands;

[TestClass]
public class CompleteBlobUploadCommandHandlerTests : BlobTestBase
{
    private const long BlobSize = 25;

    private CompleteBlobUploadCommandHandler _handler = null!;
    private Domain.Blobs.Entities.UserBlob _blob = null!;

    private static readonly IReadOnlyList<UploadedBlobPart> AllParts =
    [
        new(1, 10, "e1"),
        new(2, 10, "e2"),
        new(3, 5, "e3"),
    ];

    [TestInitialize]
    public async Task Initialize()
    {
        _handler = new CompleteBlobUploadCommandHandler(
            Repository,
            Storage,
            Configuration,
            TimeProvider
        );
        _blob = BlobTestUtils.CreatePendingBlob(User.Id, sizeInBytes: BlobSize, startedAt: Now);
        await AddBlobsAsync(_blob);
        await SetUsedStorageAsync(BlobSize);
        Storage
            .ListUploadedPartsIfExistsAsync(
                _blob.StorageKey,
                "upload-1",
                Arg.Any<CancellationToken>()
            )
            .Returns(AllParts);
        // As storage has it once completed; tests of a missing object override it.
        Storage
            .GetObjectSizeIfExistsAsync(_blob.StorageKey, Arg.Any<CancellationToken>())
            .Returns(BlobSize);
    }

    private CompleteBlobUploadCommand Command() => new(User.Id, BlobTestUtils.Hash());

    [TestMethod]
    public async Task HandleAsync_AllPartsUploaded_CompletesBlob()
    {
        // Arrange

        Storage
            .CompleteMultipartUploadIfExistsAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<UploadedBlobPart>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(true);

        // Act

        await _handler.HandleAsync(Command());

        // Assert

        (await GetBlobAsync(BlobTestUtils.Hash()))!.IsPending.Should().BeFalse();
        await Storage.DidNotReceiveWithAnyArgs().DeleteObjectAsync(default!, default);
    }

    [TestMethod]
    public async Task HandleAsync_BlobDeletedWhileCompleting_DeletesObjectAndThrowsBlobNotFoundException()
    {
        // Arrange

        Storage
            .CompleteMultipartUploadIfExistsAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<UploadedBlobPart>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(async _ =>
            {
                await AmberContext.UserBlobs.Where(b => b.Id == _blob.Id).ExecuteDeleteAsync();
                return true;
            });

        // Act & Assert

        await Assert.ThrowsExactlyAsync<BlobNotFoundException>(() =>
            _handler.HandleAsync(Command())
        );
        await Storage.Received(1).DeleteObjectAsync(_blob.StorageKey, Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task HandleAsync_UploadVanishedButObjectStored_CompletesBlob()
    {
        // Arrange

        Storage
            .CompleteMultipartUploadIfExistsAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<UploadedBlobPart>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(false);
        Storage
            .GetObjectSizeIfExistsAsync(_blob.StorageKey, Arg.Any<CancellationToken>())
            .Returns(BlobSize);

        // Act

        await _handler.HandleAsync(Command());

        // Assert

        (await GetBlobAsync(BlobTestUtils.Hash()))!.IsPending.Should().BeFalse();
    }

    [TestMethod]
    public async Task HandleAsync_UploadVanishedAndNoObjectYet_ThrowsBlobUploadCompletingExceptionAndKeepsBlob()
    {
        // Arrange

        Storage
            .CompleteMultipartUploadIfExistsAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<UploadedBlobPart>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(false);
        Storage
            .GetObjectSizeIfExistsAsync(_blob.StorageKey, Arg.Any<CancellationToken>())
            .Returns((long?)null);

        // Act & Assert

        await Assert.ThrowsExactlyAsync<BlobUploadCompletingException>(() =>
            _handler.HandleAsync(Command())
        );
        (await GetBlobAsync(BlobTestUtils.Hash()))!.IsPending.Should().BeTrue();
        (await GetUsedStorageAsync()).Should().Be(BlobSize);
    }

    [TestMethod]
    public async Task HandleAsync_UploadGoneAfterItExpired_RemovesBlobAndThrowsBlobUploadExpiredException()
    {
        // Arrange

        Storage
            .ListUploadedPartsIfExistsAsync(
                _blob.StorageKey,
                "upload-1",
                Arg.Any<CancellationToken>()
            )
            .Returns((IReadOnlyList<UploadedBlobPart>?)null);
        Storage
            .GetObjectSizeIfExistsAsync(_blob.StorageKey, Arg.Any<CancellationToken>())
            .Returns((long?)null);
        TimeProvider.GetUtcNow().Returns(new DateTimeOffset(Now.AddHours(24)));

        // Act & Assert

        await Assert.ThrowsExactlyAsync<BlobUploadExpiredException>(() =>
            _handler.HandleAsync(Command())
        );
        (await GetBlobAsync(BlobTestUtils.Hash())).Should().BeNull();
        (await GetUsedStorageAsync()).Should().Be(0);
    }

    [TestMethod]
    public async Task HandleAsync_ExpiredUploadCompletedConcurrently_KeepsReadyBlobAndStorage()
    {
        // Arrange

        // A concurrent complete ended the upload; its object isn't visible to this one's check, but
        // it records the blob as ready before this one takes the lock.
        Storage
            .ListUploadedPartsIfExistsAsync(
                _blob.StorageKey,
                "upload-1",
                Arg.Any<CancellationToken>()
            )
            .Returns((IReadOnlyList<UploadedBlobPart>?)null);
        Storage
            .GetObjectSizeIfExistsAsync(_blob.StorageKey, Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await Repository.RunLockedAsync(User.Id, async _ =>
                {
                    var blob = await Repository.GetByHashIfExistsAsync(
                        User.Id,
                        BlobTestUtils.Hash()
                    );
                    blob!.Complete(Now);
                    return true;
                });
                return (long?)null;
            });
        TimeProvider.GetUtcNow().Returns(new DateTimeOffset(Now.AddHours(24)));

        // Act

        await _handler.HandleAsync(Command());

        // Assert

        (await GetBlobAsync(BlobTestUtils.Hash()))!.IsPending.Should().BeFalse();
        (await GetUsedStorageAsync()).Should().Be(BlobSize);
    }

    [TestMethod]
    public async Task HandleAsync_UploadGoneBeforeItExpired_ThrowsBlobUploadCompletingExceptionAndKeepsBlob()
    {
        // Arrange

        // As when a concurrent complete has ended the upload but not yet produced the object.
        Storage
            .ListUploadedPartsIfExistsAsync(
                _blob.StorageKey,
                "upload-1",
                Arg.Any<CancellationToken>()
            )
            .Returns((IReadOnlyList<UploadedBlobPart>?)null);
        Storage
            .GetObjectSizeIfExistsAsync(_blob.StorageKey, Arg.Any<CancellationToken>())
            .Returns((long?)null);
        TimeProvider.GetUtcNow().Returns(new DateTimeOffset(Now.AddHours(23)));

        // Act & Assert

        await Assert.ThrowsExactlyAsync<BlobUploadCompletingException>(() =>
            _handler.HandleAsync(Command())
        );
        (await GetBlobAsync(BlobTestUtils.Hash()))!.IsPending.Should().BeTrue();
        (await GetUsedStorageAsync()).Should().Be(BlobSize);
    }

    [TestMethod]
    public async Task HandleAsync_UserDeletedWhileCompleting_DeletesObjectAndThrowsBlobNotFoundException()
    {
        // Arrange

        Storage
            .CompleteMultipartUploadIfExistsAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<IReadOnlyList<UploadedBlobPart>>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(async _ =>
            {
                await AmberContext.Users.Where(u => u.Id == User.Id).ExecuteDeleteAsync();
                return true;
            });

        // Act & Assert

        await Assert.ThrowsExactlyAsync<BlobNotFoundException>(() =>
            _handler.HandleAsync(Command())
        );
        await Storage.Received(1).DeleteObjectAsync(_blob.StorageKey, Arg.Any<CancellationToken>());
    }
}
