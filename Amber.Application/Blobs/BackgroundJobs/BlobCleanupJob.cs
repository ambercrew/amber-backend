using Amber.Application.Blobs.Configurations;
using Amber.Application.Blobs.Services;
using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Amber.Application.Blobs.BackgroundJobs;

/// <summary>
/// Aborts uploads left pending <see cref="BlobConfiguration.PendingUploadLifetimeInHours"/> after
/// their URLs were last issued, releasing their reservations.
/// </summary>
public class BlobCleanupJob(
    IServiceScopeFactory scopeFactory,
    BlobConfiguration blobConfiguration,
    TimeProvider timeProvider,
    ILogger<BlobCleanupJob> logger
) : BackgroundService
{
    internal static readonly TimeSpan RunInterval = TimeSpan.FromHours(1);
    internal const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunCleanupAsync(stoppingToken);
            await Task.Delay(RunInterval, stoppingToken);
        }
    }

    internal async Task RunCleanupAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IUserBlobRepository>();
            var storage = scope.ServiceProvider.GetRequiredService<IBlobStorageService>();
            var cutoff = timeProvider
                .GetUtcNow()
                .UtcDateTime.AddHours(-blobConfiguration.PendingUploadLifetimeInHours);

            var aborted = await AbortExpiredUploadsAsync(
                repository,
                storage,
                cutoff,
                cancellationToken
            );
            if (aborted > 0)
            {
                logger.LogInformation("Aborted {Aborted} expired upload(s).", aborted);
            }
        }
        // Filtered on the token, not the exception type: an SDK or HTTP timeout throws a
        // TaskCanceledException too, and letting it escape would fault the job and stop the host.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Failed to abort expired blob uploads.");
        }
    }

    /// <summary>Handles batches until one comes back empty or makes no progress.</summary>
    private async Task<int> AbortExpiredUploadsAsync(
        IUserBlobRepository repository,
        IBlobStorageService storage,
        DateTime cutoff,
        CancellationToken cancellationToken
    )
    {
        var aborted = 0;
        while (true)
        {
            var batch = await repository.GetPendingUploadsIssuedBeforeAsync(
                cutoff,
                BatchSize,
                cancellationToken
            );
            var failed = 0;
            foreach (var blob in batch)
            {
                try
                {
                    if (
                        await AbortExpiredUploadAsync(
                            repository,
                            storage,
                            blob,
                            cutoff,
                            cancellationToken
                        )
                    )
                    {
                        aborted++;
                    }
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    failed++;
                    logger.LogError(ex, "Failed to abort the upload of blob {BlobId}.", blob.Id);
                }
            }

            // A batch that failed throughout would come back the same, so it's left for the next run.
            if (batch.Count < BatchSize || failed == batch.Count)
            {
                return aborted;
            }
        }
    }

    /// <summary>
    /// Removes the row under the user's lock, then aborts in storage outside it, so the lock's
    /// transaction never waits on storage and an upload resumed meanwhile is never aborted.
    /// Nothing is deleted before the lock: a complete finishing meanwhile would record a blob whose
    /// object was just deleted.
    /// </summary>
    /// <returns>False if the upload was skipped, as it was resumed, completed or removed meanwhile.</returns>
    private static async Task<bool> AbortExpiredUploadAsync(
        IUserBlobRepository repository,
        IBlobStorageService storage,
        UserBlob expired,
        DateTime cutoff,
        CancellationToken cancellationToken
    )
    {
        var removed = await repository.RunLockedAsync(
            expired.UserId,
            async state =>
            {
                var blob = await repository.GetByHashIfExistsAsync(
                    expired.UserId,
                    expired.Hash,
                    cancellationToken
                );
                // Also skipped if it was resumed since the batch was read.
                if (
                    blob is null
                    || blob.Id != expired.Id
                    || !blob.IsPending
                    || blob.UploadUrlsIssuedAt >= cutoff
                )
                {
                    return false;
                }

                repository.Remove(blob);
                state.Release(blob.SizeInBytes);
                return true;
            },
            cancellationToken
        );
        if (!removed)
        {
            return false;
        }

        // If this fails, the bucket's lifecycle rule aborts the upload later.
        await storage.AbortMultipartUploadAsync(
            expired.StorageKey,
            expired.UploadId!,
            cancellationToken
        );
        // A complete finishing in storage before the abort records nothing, as the row is gone,
        // and deletes its object itself; this catches one that finished before the lock. If it
        // fails, the object is orphaned: a storage cost, never a lost file.
        await storage.DeleteObjectAsync(expired.StorageKey, cancellationToken);
        return true;
    }
}
