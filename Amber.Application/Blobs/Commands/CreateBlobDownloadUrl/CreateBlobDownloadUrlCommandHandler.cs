using Amber.Application.Blobs.Configurations;
using Amber.Application.Blobs.Dto;
using Amber.Application.Blobs.Services;
using Amber.Domain.Blobs.Repositories;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Blobs.Commands.CreateBlobDownloadUrl;

public class CreateBlobDownloadUrlCommandHandler(
    IUserBlobRepository userBlobRepository,
    IBlobStorageService blobStorageService,
    BlobConfiguration blobConfiguration,
    TimeProvider timeProvider
) : ICommandHandler<CreateBlobDownloadUrlCommand, BlobDownloadDto>
{
    public async Task<BlobDownloadDto> HandleAsync(
        CreateBlobDownloadUrlCommand command,
        CancellationToken cancellationToken = default
    )
    {
        return await userBlobRepository.RunLockedAsync(
            command.UserId,
            async state =>
            {
                var blob = await userBlobRepository.GetByHashIfExistsAsync(
                    command.UserId,
                    command.Hash,
                    cancellationToken
                );

                if (blob is null || blob.IsPending)
                {
                    throw new BlobNotFoundException("There is no such blob.");
                }

                var now = timeProvider.GetUtcNow().UtcDateTime;
                // Counts the whole blob per URL, even when the client only fetches a range of it.
                if (
                    !state.TryRecordDownload(
                        blob.SizeInBytes,
                        blobConfiguration.MaxDownloadedBytesPer30Days,
                        TimeSpan.FromDays(30),
                        now
                    )
                )
                {
                    throw new BlobUsageLimitExceededException(
                        "You have reached your download limit. Please try again later."
                    );
                }

                var expiresAt = now.AddMinutes(blobConfiguration.DownloadUrlLifetimeInMinutes);
                var url = await blobStorageService.CreateDownloadUrlAsync(
                    blob.StorageKey,
                    expiresAt
                );

                return new BlobDownloadDto(url, expiresAt, blob.SizeInBytes);
            },
            cancellationToken
        );
    }
}
