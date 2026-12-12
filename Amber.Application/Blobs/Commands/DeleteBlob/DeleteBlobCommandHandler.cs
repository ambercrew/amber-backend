using Amber.Application.Blobs.Services;
using Amber.Domain.Blobs.Repositories;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Blobs.Commands.DeleteBlob;

/// <summary>
/// The row goes under the user's lock before the object goes, outside it, so the lock's transaction
/// never waits on storage and a ready row never points at a deleted object: a start meanwhile would
/// answer "already uploaded". An upload started after it gets a new <c>BlobId</c>, so a key of its own.
/// </summary>
public class DeleteBlobCommandHandler(
    IUserBlobRepository userBlobRepository,
    IBlobStorageService blobStorageService
) : ICommandHandler<DeleteBlobCommand>
{
    public async Task HandleAsync(
        DeleteBlobCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var blob = await userBlobRepository.GetByHashIfExistsAsync(
            command.UserId,
            command.Hash,
            cancellationToken
        );
        if (blob is null)
        {
            return;
        }

        if (blob.IsPending)
        {
            await blobStorageService.AbortMultipartUploadAsync(
                blob.StorageKey,
                blob.UploadId!,
                cancellationToken
            );
        }

        await userBlobRepository.RunLockedAsync(
            command.UserId,
            async state =>
            {
                var locked = await userBlobRepository.GetByHashIfExistsAsync(
                    command.UserId,
                    command.Hash,
                    cancellationToken
                );
                // Another blob of the same content, uploaded since, has an object of its own.
                if (locked is not null && locked.Id == blob.Id)
                {
                    userBlobRepository.Remove(locked);
                    state.Release(locked.SizeInBytes);
                }

                return true;
            },
            cancellationToken
        );

        // For a pending blob too, as a complete may have finished in storage already; one finishing
        // later finds no row and deletes its own. If this fails, the object is orphaned: a storage
        // cost, never a lost file.
        await blobStorageService.DeleteObjectAsync(blob.StorageKey, cancellationToken);
    }
}
