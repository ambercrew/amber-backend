using Amber.Application.Blobs.Configurations;
using Amber.Application.Blobs.Services;
using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.Entities;
using Amber.Infrastructure.Blobs.Repositories;
using Amber.TestUtils;
using Amber.TestUtils.Users;
using Microsoft.EntityFrameworkCore;

namespace Amber.Application.Tests.Blobs;

/// <summary>Blob handlers against the real repository on SQLite, with storage substituted.</summary>
public abstract class BlobTestBase : RepositoryTestBase
{
    protected static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    protected const long PartSize = 10;

    protected UserBlobRepository Repository = null!;
    protected IBlobStorageService Storage = null!;
    protected TimeProvider TimeProvider = null!;
    protected User User = null!;

    protected BlobConfiguration Configuration = new()
    {
        MaxBlobStoragePerUserInBytes = 1000,
        MinBlobSizeInBytes = 3,
        MaxUploadedBytesPerDay = 800,
        UploadPartSizeInBytes = PartSize,
        UploadUrlLifetimeInMinutes = 60,
        PendingUploadLifetimeInHours = 24,
        DownloadUrlLifetimeInMinutes = 10,
        MaxDownloadedBytesPer30Days = 300,
    };

    [TestInitialize]
    public async Task InitializeBaseAsync()
    {
        Repository = new UserBlobRepository(AmberContext);
        Storage = Substitute.For<IBlobStorageService>();
        Storage
            .StartMultipartUploadAsync(Arg.Any<BlobStorageKey>(), Arg.Any<CancellationToken>())
            .Returns("upload-1");
        Storage
            .CreateUploadPartUrlAsync(
                Arg.Any<BlobStorageKey>(),
                Arg.Any<string>(),
                Arg.Any<int>(),
                Arg.Any<long>(),
                Arg.Any<DateTime>()
            )
            .Returns(ci =>
                $"https://storage/{ci.ArgAt<BlobStorageKey>(0)}?part={ci.ArgAt<int>(2)}"
            );
        Storage
            .CreateDownloadUrlAsync(Arg.Any<BlobStorageKey>(), Arg.Any<DateTime>())
            .Returns(ci => $"https://storage/{ci.ArgAt<BlobStorageKey>(0)}");

        RecordCallsUnderLock();

        TimeProvider = Substitute.For<TimeProvider>();
        TimeProvider.GetUtcNow().Returns(new DateTimeOffset(Now));

        User = UserTestUtils.CreateUser("blob-user");
        AmberContext.Users.Add(User);
        await AmberContext.SaveChangesAsync();
        AmberContext.ChangeTracker.Clear();
    }

    /// <summary>
    /// Storage calls made while the user's lock was held. They must not be, as the lock's
    /// transaction would hold a database connection for as long as storage takes. Presigning a URL
    /// is local, so it's allowed.
    /// </summary>
    private readonly List<string> _storageCallsUnderLock = [];

    private void RecordCallsUnderLock()
    {
        void Record(string method)
        {
            if (AmberContext.Database.CurrentTransaction is not null)
            {
                _storageCallsUnderLock.Add(method);
            }
        }

        Storage
            .WhenForAnyArgs(s => s.StartMultipartUploadAsync(default!, default))
            .Do(_ => Record(nameof(IBlobStorageService.StartMultipartUploadAsync)));
        Storage
            .WhenForAnyArgs(s => s.ListUploadedPartsIfExistsAsync(default!, default!, default))
            .Do(_ => Record(nameof(IBlobStorageService.ListUploadedPartsIfExistsAsync)));
        Storage
            .WhenForAnyArgs(s =>
                s.CompleteMultipartUploadIfExistsAsync(default!, default!, default!, default)
            )
            .Do(_ => Record(nameof(IBlobStorageService.CompleteMultipartUploadIfExistsAsync)));
        Storage
            .WhenForAnyArgs(s => s.AbortMultipartUploadAsync(default!, default!, default))
            .Do(_ => Record(nameof(IBlobStorageService.AbortMultipartUploadAsync)));
        Storage
            .WhenForAnyArgs(s => s.GetObjectSizeIfExistsAsync(default!, default))
            .Do(_ => Record(nameof(IBlobStorageService.GetObjectSizeIfExistsAsync)));
        Storage
            .WhenForAnyArgs(s => s.DeleteObjectAsync(default!, default))
            .Do(_ => Record(nameof(IBlobStorageService.DeleteObjectAsync)));
    }

    [TestCleanup]
    public void AssertNoStorageCallsUnderLock()
    {
        _storageCallsUnderLock.Should().BeEmpty("storage mustn't be called under the user's lock");
    }

    protected async Task AddBlobsAsync(params UserBlob[] blobs)
    {
        AmberContext.UserBlobs.AddRange(blobs);
        await AmberContext.SaveChangesAsync();
        AmberContext.ChangeTracker.Clear();
    }

    /// <summary>Sets the user's used storage, as earlier uploads would have.</summary>
    protected Task SetUsedStorageAsync(long bytes) => Repository.RunLockedAsync(User.Id, state =>
        {
            state.Release(long.MaxValue);
            return Task.FromResult(state.TryReserve(bytes, long.MaxValue));
        });

    protected Task<long> GetUsedStorageAsync() => Repository.GetUsedStorageInBytesAsync(User.Id);

    protected Task<UserBlob?> GetBlobAsync(Domain.Blobs.ValueObjects.BlobHash hash) =>
        AmberContext.UserBlobs.AsNoTracking().FirstOrDefaultAsync(b => b.Hash == hash);
}
