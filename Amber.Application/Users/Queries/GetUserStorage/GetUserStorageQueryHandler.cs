using Amber.Application.Blobs.Configurations;
using Amber.Application.Users.Dto;
using Amber.Domain.Blobs.Repositories;
using Amber.Domain.Sync.Configurations;
using Amber.Domain.Sync.Repositories;
using LiteBus.Queries.Abstractions;

namespace Amber.Application.Users.Queries.GetUserStorage;

public class GetUserStorageQueryHandler(
    ISyncCellRepository syncCellRepository,
    IUserBlobRepository userBlobRepository,
    SyncConfiguration syncConfiguration,
    BlobConfiguration blobConfiguration
) : IQueryHandler<GetUserStorageQuery, UserStorageDto>
{
    public async Task<UserStorageDto> HandleAsync(
        GetUserStorageQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var syncCells = await syncCellRepository.CalculateUserUsedStorageInBytesAsync(
            query.UserId,
            cancellationToken
        );
        var blobs = await userBlobRepository.GetUsedStorageInBytesAsync(
            query.UserId,
            cancellationToken
        );

        return new UserStorageDto(
            new StorageUsageDto(syncCells, syncConfiguration.MaxSyncCellsStoragePerUserInBytes),
            new StorageUsageDto(blobs, blobConfiguration.MaxBlobStoragePerUserInBytes)
        );
    }
}
