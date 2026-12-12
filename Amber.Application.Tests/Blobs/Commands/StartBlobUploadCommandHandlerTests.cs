using Amber.Application.Blobs.Commands;
using Amber.Application.Blobs.Commands.DeleteBlob;
using Amber.Application.Blobs.Commands.StartBlobUpload;
using Amber.Application.Blobs.Services;
using Amber.Application.Sync.Commands;
using Amber.Domain.Blobs.ValueObjects;
using Amber.TestUtils.Blobs;

namespace Amber.Application.Tests.Blobs.Commands;

[TestClass]
public class StartBlobUploadCommandHandlerTests : BlobTestBase
{
    private StartBlobUploadCommandHandler _handler = null!;

    [TestInitialize]
    public void Initialize()
    {
        _handler = new StartBlobUploadCommandHandler(
            Repository,
            Storage,
            Configuration,
            TimeProvider
        );
    }

    private StartBlobUploadCommand Command(long sizeInBytes = 25, char hash = 'a') =>
        new(User.Id, BlobTestUtils.Hash(hash), sizeInBytes);

    [TestMethod]
    public async Task HandleAsync_NewBlob_ReturnsOneUrlPerPartAndReservesStorage()
    {
        // Act

        var actual = await _handler.HandleAsync(Command(sizeInBytes: 25));

        // Assert

        actual.IsReady.Should().BeFalse();
        actual.PartSizeInBytes.Should().Be(PartSize);
        actual.PartUrls.Select(p => p.PartNumber).Should().Equal(1, 2, 3);
        actual.UrlsExpireAt.Should().Be(Now.AddMinutes(60));

        var blob = await GetBlobAsync(BlobTestUtils.Hash());
        blob!.IsPending.Should().BeTrue();
        blob.UploadId.Should().Be("upload-1");
        (await GetUsedStorageAsync()).Should().Be(25);
        await Storage
            .Received(1)
            .StartMultipartUploadAsync(blob.StorageKey, Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task HandleAsync_BlobAlreadyReady_ReturnsReadyWithoutUploading()
    {
        // Arrange

        await AddBlobsAsync(BlobTestUtils.CreateReadyBlob(User.Id, sizeInBytes: 25));

        // Act

        var actual = await _handler.HandleAsync(Command(sizeInBytes: 25));

        // Assert

        actual.IsReady.Should().BeTrue();
        actual.PartUrls.Should().BeEmpty();
        await Storage.DidNotReceiveWithAnyArgs().StartMultipartUploadAsync(default!, default);
    }

    [TestMethod]
    public async Task HandleAsync_UploadPending_ResumesWithFreshUrlsForSameUpload()
    {
        // Arrange

        await AddBlobsAsync(
            BlobTestUtils.CreatePendingBlob(
                User.Id,
                sizeInBytes: 25,
                uploadId: "existing",
                startedAt: Now.AddHours(-23)
            )
        );
        await SetUsedStorageAsync(25);
        Storage
            .ListUploadedPartsIfExistsAsync(
                Arg.Any<BlobStorageKey>(),
                "existing",
                Arg.Any<CancellationToken>()
            )
            .Returns([]);

        // Act

        var actual = await _handler.HandleAsync(Command(sizeInBytes: 25));

        // Assert

        actual.PartUrls.Should().HaveCount(3);
        (await GetUsedStorageAsync()).Should().Be(25);
        await Storage
            .Received(3)
            .CreateUploadPartUrlAsync(
                Arg.Any<BlobStorageKey>(),
                "existing",
                Arg.Any<int>(),
                Arg.Any<long>(),
                Arg.Any<DateTime>()
            );
        await Storage.DidNotReceiveWithAnyArgs().StartMultipartUploadAsync(default!, default);
        (await GetBlobAsync(BlobTestUtils.Hash()))!.UploadUrlsIssuedAt.Should().Be(Now);
    }

    [TestMethod]
    public async Task HandleAsync_PendingUploadGoneFromStorage_ReplacesItWithNewUpload()
    {
        // Arrange

        var lost = BlobTestUtils.CreatePendingBlob(
            User.Id,
            sizeInBytes: 25,
            uploadId: "lost",
            startedAt: Now.AddHours(-1)
        );
        await AddBlobsAsync(lost);
        await SetUsedStorageAsync(25);
        Storage
            .ListUploadedPartsIfExistsAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>()
            )
            .Returns((IReadOnlyList<UploadedBlobPart>?)null);
        Storage
            .GetObjectSizeIfExistsAsync(Arg.Any<BlobStorageKey>(), Arg.Any<CancellationToken>())
            .Returns((long?)null);

        // Act

        var actual = await _handler.HandleAsync(Command(sizeInBytes: 25));

        // Assert

        actual.PartUrls.Should().HaveCount(3);
        var blob = await GetBlobAsync(BlobTestUtils.Hash());
        blob!.Id.Should().NotBe(lost.Id);
        blob.UploadId.Should().Be("upload-1");
        (await GetUsedStorageAsync()).Should().Be(25);
        await Storage
            .DidNotReceive()
            .CreateUploadPartUrlAsync(
                Arg.Any<BlobStorageKey>(),
                "lost",
                Arg.Any<int>(),
                Arg.Any<long>(),
                Arg.Any<DateTime>()
            );
    }

    [TestMethod]
    public async Task HandleAsync_PendingUploadCompletedInStorage_ResumesSameUpload()
    {
        // Arrange

        var blob = BlobTestUtils.CreatePendingBlob(User.Id, sizeInBytes: 25, uploadId: "existing");
        await AddBlobsAsync(blob);
        await SetUsedStorageAsync(25);
        Storage
            .ListUploadedPartsIfExistsAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>()
            )
            .Returns((IReadOnlyList<UploadedBlobPart>?)null);
        Storage
            .GetObjectSizeIfExistsAsync(Arg.Any<BlobStorageKey>(), Arg.Any<CancellationToken>())
            .Returns(25L);

        // Act

        await _handler.HandleAsync(Command(sizeInBytes: 25));

        // Assert

        // A complete is recording it, so it's left for that complete.
        (await GetBlobAsync(BlobTestUtils.Hash()))!.Id.Should().Be(blob.Id);
        await Storage.DidNotReceiveWithAnyArgs().StartMultipartUploadAsync(default!, default);
    }

    [TestMethod]
    public async Task HandleAsync_SameHashDifferentSize_ThrowsBlobUploadConflictException()
    {
        // Arrange

        await AddBlobsAsync(BlobTestUtils.CreateReadyBlob(User.Id, sizeInBytes: 25));

        // Act & Assert

        await Assert.ThrowsExactlyAsync<BlobUploadConflictException>(() =>
            _handler.HandleAsync(Command(sizeInBytes: 26))
        );
    }

    [TestMethod]
    [DataRow(2L)]
    [DataRow(0L)]
    [DataRow(-1L)]
    public async Task HandleAsync_UnderMinBlobSize_ThrowsInvalidOperationException(long sizeInBytes)
    {
        // Act & Assert

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            _handler.HandleAsync(Command(sizeInBytes: sizeInBytes))
        );
    }

    [TestMethod]
    public async Task HandleAsync_LargerThanWholeQuota_ThrowsBlobTooLargeException()
    {
        // Act & Assert

        await Assert.ThrowsExactlyAsync<BlobTooLargeException>(() =>
            _handler.HandleAsync(Command(sizeInBytes: 1001))
        );
    }

    [TestMethod]
    public async Task HandleAsync_AsLargeAsWholeQuota_StartsUpload()
    {
        // Arrange

        var handler = new StartBlobUploadCommandHandler(
            Repository,
            Storage,
            new()
            {
                MaxBlobStoragePerUserInBytes = 1000,
                MaxUploadedBytesPerDay = 1000,
                UploadPartSizeInBytes = PartSize,
            },
            TimeProvider
        );

        // Act

        var actual = await handler.HandleAsync(Command(sizeInBytes: 1000));

        // Assert

        actual.PartUrls.Should().HaveCount(100);
    }

    [TestMethod]
    [DataRow(20, new long[] { 10, 10 })]
    [DataRow(25, new long[] { 10, 10, 5 })]
    [DataRow(3, new long[] { 3 })]
    public async Task HandleAsync_NewBlob_LimitsEachUrlToItsPartsSize(
        int sizeInBytes,
        long[] expectedPartSizes
    )
    {
        // Act

        await _handler.HandleAsync(Command(sizeInBytes: sizeInBytes));

        // Assert

        Storage
            .ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(Storage.CreateUploadPartUrlAsync))
            .Select(c => (long)c.GetArguments()[3]!)
            .Should()
            .Equal(expectedPartSizes);
    }

    [TestMethod]
    public async Task HandleAsync_WouldExceedQuota_ThrowsInsufficientStorageExceptionAndStartsNothing()
    {
        // Arrange

        await SetUsedStorageAsync(990);

        // Act & Assert

        await Assert.ThrowsExactlyAsync<InsufficientStorageException>(() =>
            _handler.HandleAsync(Command(sizeInBytes: 11))
        );
        (await GetBlobAsync(BlobTestUtils.Hash())).Should().BeNull();
        (await GetUsedStorageAsync()).Should().Be(990);
        await Storage.DidNotReceiveWithAnyArgs().StartMultipartUploadAsync(default!, default);
    }

    [TestMethod]
    public async Task HandleAsync_OverDailyUploadLimit_ThrowsBlobUsageLimitExceededException()
    {
        // Arrange

        await _handler.HandleAsync(Command(sizeInBytes: 400, hash: 'b'));
        await _handler.HandleAsync(Command(sizeInBytes: 380, hash: 'c'));

        // Act & Assert

        await Assert.ThrowsExactlyAsync<BlobUsageLimitExceededException>(() =>
            _handler.HandleAsync(Command(sizeInBytes: 25))
        );
    }

    [TestMethod]
    public async Task HandleAsync_OverDailyLimitAndQuota_ThrowsInsufficientStorageException()
    {
        // Arrange

        await _handler.HandleAsync(Command(sizeInBytes: 400, hash: 'b'));
        await _handler.HandleAsync(Command(sizeInBytes: 380, hash: 'c'));
        await SetUsedStorageAsync(990);

        // Act & Assert

        await Assert.ThrowsExactlyAsync<InsufficientStorageException>(() =>
            _handler.HandleAsync(Command(sizeInBytes: 25))
        );
    }

    [TestMethod]
    public async Task HandleAsync_OverDailyUploadLimit_AbortsUploadItStarted()
    {
        // Arrange

        await _handler.HandleAsync(Command(sizeInBytes: 400, hash: 'b'));
        await _handler.HandleAsync(Command(sizeInBytes: 380, hash: 'c'));
        Storage
            .StartMultipartUploadAsync(Arg.Any<BlobStorageKey>(), Arg.Any<CancellationToken>())
            .Returns("refused");

        // Act

        var act = () => _handler.HandleAsync(Command(sizeInBytes: 25));

        // Assert

        await act.Should().ThrowExactlyAsync<BlobUsageLimitExceededException>();
        await Storage
            .Received(1)
            .AbortMultipartUploadAsync(
                Arg.Any<BlobStorageKey>(),
                "refused",
                Arg.Any<CancellationToken>()
            );
        (await GetBlobAsync(BlobTestUtils.Hash())).Should().BeNull();
    }

    [TestMethod]
    public async Task HandleAsync_SameBlobStartedConcurrently_AbortsOwnUploadAndResumesTheOther()
    {
        // Arrange

        // The other request saves its blob while this one is starting its upload in storage.
        Storage
            .StartMultipartUploadAsync(Arg.Any<BlobStorageKey>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await AddBlobsAsync(
                    BlobTestUtils.CreatePendingBlob(User.Id, sizeInBytes: 25, uploadId: "theirs")
                );
                return "ours";
            });

        // Act

        var actual = await _handler.HandleAsync(Command(sizeInBytes: 25));

        // Assert

        actual.PartUrls.Should().HaveCount(3);
        await Storage
            .Received(3)
            .CreateUploadPartUrlAsync(
                Arg.Any<BlobStorageKey>(),
                "theirs",
                Arg.Any<int>(),
                Arg.Any<long>(),
                Arg.Any<DateTime>()
            );
        await Storage
            .Received(1)
            .AbortMultipartUploadAsync(
                Arg.Any<BlobStorageKey>(),
                "ours",
                Arg.Any<CancellationToken>()
            );
    }

    [TestMethod]
    public async Task HandleAsync_DeletedUploadsWithinDailyLimit_StillCountsThemAndThrowsBlobUsageLimitExceededException()
    {
        // Arrange

        var deleteHandler = new DeleteBlobCommandHandler(Repository, Storage);
        foreach (var hash in "bc")
        {
            await _handler.HandleAsync(Command(sizeInBytes: 400, hash: hash));
            await deleteHandler.HandleAsync(
                new DeleteBlobCommand(User.Id, BlobTestUtils.Hash(hash))
            );
        }

        // Act & Assert

        await Assert.ThrowsExactlyAsync<BlobUsageLimitExceededException>(() =>
            _handler.HandleAsync(Command(sizeInBytes: 25))
        );
    }

    [TestMethod]
    public async Task HandleAsync_DailyWindowPassed_AllowsUploadAgain()
    {
        // Arrange

        await _handler.HandleAsync(Command(sizeInBytes: 400, hash: 'b'));
        await _handler.HandleAsync(Command(sizeInBytes: 380, hash: 'c'));
        TimeProvider.GetUtcNow().Returns(new DateTimeOffset(Now.AddDays(1)));

        // Act

        var actual = await _handler.HandleAsync(Command(sizeInBytes: 25));

        // Assert

        actual.IsReady.Should().BeFalse();
    }
}
