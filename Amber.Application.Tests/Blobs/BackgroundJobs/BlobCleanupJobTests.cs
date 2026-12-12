using Amber.Application.Blobs.BackgroundJobs;
using Amber.Application.Blobs.Services;
using Amber.Domain.Blobs.Repositories;
using Amber.Domain.Blobs.ValueObjects;
using Amber.TestUtils.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Amber.Application.Tests.Blobs.BackgroundJobs;

[TestClass]
public class BlobCleanupJobTests : BlobTestBase
{
    private BlobCleanupJob _job = null!;

    [TestInitialize]
    public void Initialize()
    {
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IUserBlobRepository)).Returns(Repository);
        provider.GetService(typeof(IBlobStorageService)).Returns(Storage);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(provider);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        _job = new BlobCleanupJob(
            scopeFactory,
            Configuration,
            TimeProvider,
            Substitute.For<ILogger<BlobCleanupJob>>()
        );
    }

    [TestMethod]
    public async Task RunCleanupAsync_ExpiredPendingUpload_AbortsDeletesObjectAndReleasesStorage()
    {
        // Arrange

        var blob = BlobTestUtils.CreatePendingBlob(User.Id, startedAt: Now.AddHours(-25));
        await AddBlobsAsync(blob);
        await SetUsedStorageAsync(blob.SizeInBytes);

        // Act

        await _job.RunCleanupAsync(CancellationToken.None);

        // Assert

        (await GetBlobAsync(blob.Hash)).Should().BeNull();
        (await GetUsedStorageAsync()).Should().Be(0);
        await Storage
            .Received(1)
            .AbortMultipartUploadAsync(blob.StorageKey, "upload-1", Arg.Any<CancellationToken>());
        // Only after the row goes, for a complete that raced the abort.
        await Storage.Received(1).DeleteObjectAsync(blob.StorageKey, Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task RunCleanupAsync_OldUploadResumedRecently_KeepsIt()
    {
        // Arrange

        var blob = BlobTestUtils.CreatePendingBlob(User.Id, startedAt: Now.AddHours(-25));
        blob.Resume(Now.AddHours(-1));
        await AddBlobsAsync(blob);

        // Act

        await _job.RunCleanupAsync(CancellationToken.None);

        // Assert

        (await GetBlobAsync(blob.Hash)).Should().NotBeNull();
        await Storage
            .DidNotReceiveWithAnyArgs()
            .AbortMultipartUploadAsync(default!, default!, default);
    }

    [TestMethod]
    public async Task RunCleanupAsync_StorageTimesOut_LogsAndDoesNotThrow()
    {
        // Arrange

        await AddBlobsAsync(BlobTestUtils.CreatePendingBlob(User.Id, startedAt: Now.AddHours(-25)));
        Storage
            .AbortMultipartUploadAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(Task.FromException(new TaskCanceledException("The request timed out.")));

        // Act

        var act = () => _job.RunCleanupAsync(CancellationToken.None);

        // Assert

        await act.Should().NotThrowAsync();
    }
}
