using Amber.Application.Blobs.Configurations;
using Amber.Application.Blobs.Dto;
using Amber.Application.Blobs.Services;
using Amber.Application.Sync.Commands;
using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.Repositories;
using Amber.Domain.Blobs.ValueObjects;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Blobs.Commands.StartBlobUpload;

public class StartBlobUploadCommandHandler(
    IUserBlobRepository userBlobRepository,
    IBlobStorageService blobStorageService,
    BlobConfiguration blobConfiguration,
    TimeProvider timeProvider
) : ICommandHandler<StartBlobUploadCommand, BlobUploadDto>
{
    // A blob read outside the lock can change before it's taken; past this, the client retries.
    private const int MaxAttempts = 3;

    public async Task<BlobUploadDto> HandleAsync(
        StartBlobUploadCommand command,
        CancellationToken cancellationToken = default
    )
    {
        Validate(command.SizeInBytes);

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var result = await TryStartAsync(command, cancellationToken);
            if (result is not null)
            {
                return result;
            }
        }

        throw new BlobUploadConflictException(
            "The file changed while its upload was starting. Please try again."
        );
    }

    /// <summary>
    /// Starts a new upload in storage before taking the user's lock, so the lock's transaction never
    /// waits on storage; under the lock the blob is read again and the upload kept only if it's
    /// still needed. Returns null when the blob vanished in between, to try again.
    /// </summary>
    private async Task<BlobUploadDto?> TryStartAsync(
        StartBlobUploadCommand command,
        CancellationToken cancellationToken
    )
    {
        var unlocked = await userBlobRepository.GetByHashIfExistsAsync(
            command.UserId,
            command.Hash,
            cancellationToken
        );
        ThrowIfConflicting(unlocked, command.SizeInBytes);

        // A pending upload that storage dropped (the bucket's lifecycle rule counts from its start,
        // which resuming doesn't move) is replaced: resuming it would hand out dead URLs for good.
        var lost =
            unlocked is { IsPending: true } && await IsUploadLostAsync(unlocked, cancellationToken)
                ? unlocked.Id
                : (BlobId?)null;

        (BlobId Id, string UploadId)? started = null;
        if (unlocked is null || lost is not null)
        {
            // Checked again under the lock; this only saves starting an upload that can't be kept.
            var used = await userBlobRepository.GetUsedStorageInBytesAsync(
                command.UserId,
                cancellationToken
            );
            // The lost upload's reservation is released when it's replaced.
            var replacing = lost is not null ? command.SizeInBytes : 0;
            if (
                used - replacing + command.SizeInBytes
                > blobConfiguration.MaxBlobStoragePerUserInBytes
            )
            {
                throw StorageFull();
            }

            started = await StartInStorageAsync(command, cancellationToken);
        }

        var kept = false;
        try
        {
            return await userBlobRepository.RunLockedAsync(
                command.UserId,
                async state =>
                {
                    var now = timeProvider.GetUtcNow().UtcDateTime;
                    var blob = await userBlobRepository.GetByHashIfExistsAsync(
                        command.UserId,
                        command.Hash,
                        cancellationToken
                    );
                    ThrowIfConflicting(blob, command.SizeInBytes);

                    if (blob is { IsPending: false })
                    {
                        return new BlobUploadDto(
                            true,
                            blobConfiguration.UploadPartSizeInBytes,
                            [],
                            null
                        );
                    }

                    if (blob is not null && blob.Id == lost)
                    {
                        userBlobRepository.Remove(blob);
                        state.Release(blob.SizeInBytes);
                        blob = null;
                    }

                    if (blob is null)
                    {
                        if (started is null)
                        {
                            return null;
                        }

                        ReserveOrThrow(state, command.SizeInBytes, now);
                        blob = UserBlob.StartUpload(
                            started.Value.Id,
                            command.UserId,
                            command.Hash,
                            command.SizeInBytes,
                            started.Value.UploadId,
                            now
                        );
                        await userBlobRepository.AddAsync(blob);
                        kept = true;
                    }
                    else
                    {
                        // Pushes back its expiry, so the cleanup job doesn't abort it under the new URLs.
                        blob.Resume(now);
                    }

                    return await CreateUploadDtoAsync(blob, now);
                },
                cancellationToken
            );
        }
        finally
        {
            if (started is not null && !kept)
            {
                await AbortUnusedAsync(command, started.Value);
            }
        }
    }

    /// <summary>
    /// True if storage no longer has the upload, nor an object a complete made from it. A complete
    /// still finishing may briefly look lost too; it then finds its row replaced and deletes its
    /// object, and the client starts over.
    /// </summary>
    private async Task<bool> IsUploadLostAsync(UserBlob blob, CancellationToken cancellationToken)
    {
        var parts = await blobStorageService.ListUploadedPartsIfExistsAsync(
            blob.StorageKey,
            blob.UploadId!,
            cancellationToken
        );
        return parts is null
            && await blobStorageService.GetObjectSizeIfExistsAsync(
                blob.StorageKey,
                cancellationToken
            )
                is null;
    }

    private static InsufficientStorageException StorageFull() =>
        new("Your storage for files is full. Delete some files to upload more.");

    private static void ThrowIfConflicting(UserBlob? blob, long sizeInBytes)
    {
        if (blob is not null && blob.SizeInBytes != sizeInBytes)
        {
            throw new BlobUploadConflictException(
                "A blob with this hash but a different size already exists."
            );
        }
    }

    private async Task<(BlobId Id, string UploadId)> StartInStorageAsync(
        StartBlobUploadCommand command,
        CancellationToken cancellationToken
    )
    {
        var id = BlobId.New();
        var uploadId = await blobStorageService.StartMultipartUploadAsync(
            BlobStorageKey.For(command.UserId, id),
            cancellationToken
        );
        return (id, uploadId);
    }

    /// <summary>
    /// Aborts an upload that wasn't kept: refused by a limit, raced by another start, or not saved.
    /// Best effort, as the bucket's lifecycle rule aborts any that this misses.
    /// </summary>
    private async Task AbortUnusedAsync(
        StartBlobUploadCommand command,
        (BlobId Id, string UploadId) started
    )
    {
        try
        {
            await blobStorageService.AbortMultipartUploadAsync(
                BlobStorageKey.For(command.UserId, started.Id),
                started.UploadId,
                CancellationToken.None
            );
        }
        catch (Exception)
        {
            // Not worth failing the request (or hiding its own error) over.
        }
    }

    private void Validate(long sizeInBytes)
    {
        if (sizeInBytes < blobConfiguration.MinBlobSizeInBytes)
        {
            throw new InvalidOperationException(
                $"Files under {blobConfiguration.MinBlobSizeInBytes} bytes are synced as cells, not blobs."
            );
        }

        // Told apart from full storage, as deleting other files wouldn't make it fit.
        if (sizeInBytes > blobConfiguration.MaxBlobStoragePerUserInBytes)
        {
            throw new BlobTooLargeException("This file is too large to store.");
        }
    }

    /// <summary>
    /// Counts the upload against the user's storage and daily limits; a throw undoes both. Storage
    /// comes first, as waiting for tomorrow wouldn't help a user whose storage is full.
    /// </summary>
    private void ReserveOrThrow(UserBlobState state, long sizeInBytes, DateTime now)
    {
        if (!state.TryReserve(sizeInBytes, blobConfiguration.MaxBlobStoragePerUserInBytes))
        {
            throw StorageFull();
        }

        if (
            !state.TryRecordUpload(
                sizeInBytes,
                blobConfiguration.MaxUploadedBytesPerDay,
                TimeSpan.FromDays(1),
                now
            )
        )
        {
            throw new BlobUsageLimitExceededException(
                "You have reached today's upload limit. Please try again later."
            );
        }
    }

    private async Task<BlobUploadDto> CreateUploadDtoAsync(UserBlob blob, DateTime now)
    {
        var expiresAt = now.AddMinutes(blobConfiguration.UploadUrlLifetimeInMinutes);
        var partSize = blobConfiguration.UploadPartSizeInBytes;

        var urls = new List<BlobPartUploadUrlDto>();
        foreach (var (index, sizeInBytes) in blob.GetPartSizes(partSize).Index())
        {
            var partNumber = index + 1;
            var url = await blobStorageService.CreateUploadPartUrlAsync(
                blob.StorageKey,
                blob.UploadId!,
                partNumber,
                sizeInBytes,
                expiresAt
            );
            urls.Add(new BlobPartUploadUrlDto(partNumber, url));
        }

        return new BlobUploadDto(false, partSize, urls, expiresAt);
    }
}
