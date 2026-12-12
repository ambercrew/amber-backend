using Amber.Application.Blobs.Commands.DeleteBlob;
using Amber.Domain.Blobs.ValueObjects;
using Amber.TestUtils.Blobs;
using Microsoft.EntityFrameworkCore;

namespace Amber.Application.Tests.Blobs.Commands;

[TestClass]
public class DeleteBlobCommandHandlerTests : BlobTestBase
{
    private DeleteBlobCommandHandler _handler = null!;

    [TestInitialize]
    public void Initialize()
    {
        _handler = new DeleteBlobCommandHandler(Repository, Storage);
    }

    private DeleteBlobCommand Command() => new(User.Id, BlobTestUtils.Hash());

    [TestMethod]
    public async Task HandleAsync_ReadyBlob_DeletesObjectAndRowAndFreesStorage()
    {
        // Arrange

        var blob = BlobTestUtils.CreateReadyBlob(User.Id, sizeInBytes: 25);
        await AddBlobsAsync(blob);
        await SetUsedStorageAsync(40);

        // Act

        await _handler.HandleAsync(Command());

        // Assert

        await Storage.Received(1).DeleteObjectAsync(blob.StorageKey, Arg.Any<CancellationToken>());
        await Storage
            .DidNotReceiveWithAnyArgs()
            .AbortMultipartUploadAsync(default!, default!, default);
        (await GetBlobAsync(blob.Hash)).Should().BeNull();
        (await GetUsedStorageAsync()).Should().Be(15);
    }

    [TestMethod]
    public async Task HandleAsync_PendingBlob_AbortsUploadAndDeletesAnyObject()
    {
        // Arrange

        var blob = BlobTestUtils.CreatePendingBlob(User.Id, sizeInBytes: 25);
        await AddBlobsAsync(blob);
        await SetUsedStorageAsync(25);

        // Act

        await _handler.HandleAsync(Command());

        // Assert

        await Storage
            .Received(1)
            .AbortMultipartUploadAsync(blob.StorageKey, "upload-1", Arg.Any<CancellationToken>());
        // After the row goes, for a complete that finished in storage first.
        await Storage.Received(1).DeleteObjectAsync(blob.StorageKey, Arg.Any<CancellationToken>());
        (await GetBlobAsync(blob.Hash)).Should().BeNull();
        (await GetUsedStorageAsync()).Should().Be(0);
    }

    [TestMethod]
    public async Task HandleAsync_AbortFails_KeepsRowForRetry()
    {
        // Arrange

        var blob = BlobTestUtils.CreatePendingBlob(User.Id, sizeInBytes: 25);
        await AddBlobsAsync(blob);
        await SetUsedStorageAsync(25);
        Storage
            .AbortMultipartUploadAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(Task.FromException(new HttpRequestException("Storage is down.")));

        // Act & Assert

        await Assert.ThrowsExactlyAsync<HttpRequestException>(() =>
            _handler.HandleAsync(Command())
        );
        (await GetBlobAsync(blob.Hash)).Should().NotBeNull();
        (await GetUsedStorageAsync()).Should().Be(25);
    }

    [TestMethod]
    public async Task HandleAsync_ReadyBlob_RemovesRowBeforeDeletingObject()
    {
        // Arrange

        var blob = BlobTestUtils.CreateReadyBlob(User.Id, sizeInBytes: 25);
        await AddBlobsAsync(blob);
        await SetUsedStorageAsync(25);
        var rowExistedAtDelete = true;
        Storage
            .When(s => s.DeleteObjectAsync(blob.StorageKey, Arg.Any<CancellationToken>()))
            .Do(_ =>
                rowExistedAtDelete = AmberContext.UserBlobs.AsNoTracking().Any(b => b.Id == blob.Id)
            );

        // Act

        await _handler.HandleAsync(Command());

        // Assert

        // Otherwise a start in between would see the ready row and skip uploading the deleted content.
        rowExistedAtDelete.Should().BeFalse();
    }

    [TestMethod]
    public async Task HandleAsync_NoSuchBlob_DoesNothing()
    {
        // Act

        await _handler.HandleAsync(Command());

        // Assert

        await Storage.DidNotReceiveWithAnyArgs().DeleteObjectAsync(default!, default);
    }
}
