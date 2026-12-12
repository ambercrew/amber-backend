using Amber.Application.Blobs.Configurations;
using Amber.Application.Users.Dto;
using Amber.Application.Users.Queries.GetUserStorage;
using Amber.Domain.Blobs.Repositories;
using Amber.Domain.Sync.Configurations;
using Amber.Domain.Sync.Repositories;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Application.Tests.Users.Queries.GetUserStorage;

[TestClass]
public class GetUserStorageQueryHandlerTests
{
    [TestMethod]
    public async Task HandleAsync_ValidInput_ReturnsEachUsageWithItsOwnLimit()
    {
        // Arrange

        var userId = UserId.New();
        var syncCellRepository = Substitute.For<ISyncCellRepository>();
        syncCellRepository.CalculateUserUsedStorageInBytesAsync(userId).Returns(30);
        var userBlobRepository = Substitute.For<IUserBlobRepository>();
        userBlobRepository.GetUsedStorageInBytesAsync(userId).Returns(400);
        var handler = new GetUserStorageQueryHandler(
            syncCellRepository,
            userBlobRepository,
            new SyncConfiguration { MaxSyncCellsStoragePerUserInBytes = 100 },
            new BlobConfiguration { MaxBlobStoragePerUserInBytes = 1000 }
        );

        // Act

        var actual = await handler.HandleAsync(new GetUserStorageQuery(userId));

        // Assert

        actual
            .Should()
            .Be(new UserStorageDto(new StorageUsageDto(30, 100), new StorageUsageDto(400, 1000)));
    }
}
