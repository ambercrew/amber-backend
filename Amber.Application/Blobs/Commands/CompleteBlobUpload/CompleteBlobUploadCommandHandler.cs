using Amber.Application.Blobs.Configurations;
using Amber.Application.Blobs.Services;
using Amber.Application.Users.Commands;
using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.Repositories;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Blobs.Commands.CompleteBlobUpload;

public class CompleteBlobUploadCommandHandler(
    IUserBlobRepository userBlobRepository,
    IBlobStorageService blobStorageService,
    BlobConfiguration blobConfiguration,
    TimeProvider timeProvider
) : ICommandHandler<CompleteBlobUploadCommand>
{
    public async Task HandleAsync(
        CompleteBlobUploadCommand command,
        CancellationToken cancellationToken = default
    )
    {
        // Read without the lock: completing can take a while for a big file, and a racing complete
        // or delete is caught by the storage call failing or by the re-check under the lock.
        var blob = await userBlobRepository.GetByHashIfExistsAsync(
            command.UserId,
            command.Hash,
            cancellationToken
        );
        if (blob is null)
        {
            throw new BlobNotFoundException("There is no upload of this blob.");
        }

        if (!blob.IsPending)
        {
            return;
        }

        var key = blob.StorageKey;
        var parts = await blobStorageService.ListUploadedPartsIfExistsAsync(
            key,
            blob.UploadId!,
            cancellationToken
        );
        if (parts is not null)
        {
            ThrowIfIncomplete(blob, parts);
            // False when the upload vanished since listing it; the object check below sorts it out.
            await blobStorageService.CompleteMultipartUploadIfExistsAsync(
                key,
                blob.UploadId!,
                parts,
                cancellationToken
            );
        }

        // Done by now, by this complete or an earlier one that failed before recording it; if not,
        // a concurrent complete is still finishing, or the upload expired.
        if (
            await blobStorageService.GetObjectSizeIfExistsAsync(key, cancellationToken)
            != blob.SizeInBytes
        )
        {
            // Not yet expired, so a concurrent complete may still produce the object: removing the
            // upload now would make that complete delete the object it just made.
            if (!HasExpired(blob))
            {
                throw new BlobUploadCompletingException(
                    "The upload is being completed. Please try again shortly."
                );
            }

            switch (await TryRemoveExpiredAsync(command, blob, cancellationToken))
            {
                case ExpiredUploadOutcome.Removed:
                    throw new BlobUploadExpiredException(
                        "The upload expired. Please start it again."
                    );
                case ExpiredUploadOutcome.Completed:
                    return;
                case ExpiredUploadOutcome.Resumed:
                    throw new BlobUploadCompletingException(
                        "The upload is being completed. Please try again shortly."
                    );
                default:
                    throw new BlobNotFoundException("There is no upload of this blob.");
            }
        }

        if (!await TryRecordCompletedAsync(command, blob, cancellationToken))
        {
            // Its blob or account was deleted while completing, so the object has no row to account
            // for it or ever purge it. Deleted after the lock, so its transaction doesn't wait.
            await blobStorageService.DeleteObjectAsync(key, cancellationToken);
            throw new BlobNotFoundException("The upload was cancelled while completing.");
        }
    }

    /// <summary>
    /// Past the point where the cleanup job aborts it. A concurrent complete may still finish it
    /// before the job runs, so removing it must re-check under the lock.
    /// </summary>
    private bool HasExpired(UserBlob blob) =>
        blob.UploadUrlsIssuedAt
        <= timeProvider
            .GetUtcNow()
            .UtcDateTime.AddHours(-blobConfiguration.PendingUploadLifetimeInHours);

    /// <returns>False if the blob or the user was deleted, or the blob started again, meanwhile.</returns>
    private async Task<bool> TryRecordCompletedAsync(
        CompleteBlobUploadCommand command,
        UserBlob blob,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await userBlobRepository.RunLockedAsync(
                command.UserId,
                async _ =>
                {
                    var locked = await userBlobRepository.GetByHashIfExistsAsync(
                        command.UserId,
                        command.Hash,
                        cancellationToken
                    );
                    if (locked is null || locked.Id != blob.Id)
                    {
                        return false;
                    }

                    if (locked.IsPending)
                    {
                        locked.Complete(timeProvider.GetUtcNow().UtcDateTime);
                    }

                    return true;
                },
                cancellationToken
            );
        }
        catch (UserNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Checks every part is there with the expected size, so the stored object can never be bigger
    /// than the storage reserved for it.
    /// </summary>
    private void ThrowIfIncomplete(UserBlob blob, IReadOnlyList<UploadedBlobPart> parts)
    {
        var expectedSizes = blob.GetPartSizes(blobConfiguration.UploadPartSizeInBytes);
        var sizesByNumber = parts.ToDictionary(p => p.PartNumber, p => p.SizeInBytes);
        var missing = Enumerable
            .Range(1, expectedSizes.Count)
            .Where(number =>
                !sizesByNumber.TryGetValue(number, out var size)
                || size != expectedSizes[number - 1]
            )
            .ToList();

        if (missing.Count > 0 || parts.Count != expectedSizes.Count)
        {
            throw new BlobUploadIncompleteException(
                missing.Count > 0
                    ? $"Parts {string.Join(", ", missing)} are missing or the wrong size."
                    : "The upload has unexpected parts."
            );
        }
    }

    private enum ExpiredUploadOutcome
    {
        Removed,
        Completed,
        Resumed,
        Gone,
    }

    /// <summary>
    /// Removes the upload and releases its storage, unless a concurrent complete recorded it as ready
    /// or a resume renewed it meanwhile.
    /// </summary>
    private Task<ExpiredUploadOutcome> TryRemoveExpiredAsync(
        CompleteBlobUploadCommand command,
        UserBlob blob,
        CancellationToken cancellationToken
    ) =>
        userBlobRepository.RunLockedAsync(
            command.UserId,
            async state =>
            {
                var locked = await userBlobRepository.GetByHashIfExistsAsync(
                    command.UserId,
                    command.Hash,
                    cancellationToken
                );
                if (locked is null || locked.Id != blob.Id)
                {
                    return ExpiredUploadOutcome.Gone;
                }

                if (!locked.IsPending)
                {
                    return ExpiredUploadOutcome.Completed;
                }

                if (!HasExpired(locked))
                {
                    return ExpiredUploadOutcome.Resumed;
                }

                userBlobRepository.Remove(locked);
                state.Release(locked.SizeInBytes);
                return ExpiredUploadOutcome.Removed;
            },
            cancellationToken
        );
}
