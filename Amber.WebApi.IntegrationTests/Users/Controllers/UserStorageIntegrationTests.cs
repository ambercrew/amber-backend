using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Amber.Application.Users.Dto;
using Amber.Domain.Blobs.Entities;
using Amber.Domain.Sync.Entities;

namespace Amber.WebApi.IntegrationTests.Users.Controllers;

[TestClass]
public class UserStorageIntegrationTests : AuthSessionIntegrationTestBase
{
    private const string Uri = "/api/v1/user/storage";

    [TestMethod]
    public async Task GetStorage_NothingStored_ReturnsZeroUsedWithConfiguredLimits()
    {
        // Arrange

        var signIn = await SignInAsync(await SignUpAsync());

        // Act

        var actual = await GetStorageAsync(signIn.Token);

        // Assert

        actual
            .Should()
            .Be(
                new UserStorageDto(
                    new StorageUsageDto(0, 75_000_000),
                    new StorageUsageDto(0, 200_000_000)
                )
            );
    }

    [TestMethod]
    public async Task GetStorage_TwoUsersWithStoredData_ReturnsOnlySignedInUsers()
    {
        // Arrange

        var signIn = await SignInAsync(await SignUpAsync());
        var other = await SignInAsync(await SignUpAsync());
        await WithDatabaseAsync(async context =>
        {
            foreach (var (user, cells, blobs) in new[] { (signIn, 30, 400), (other, 5, 6) })
            {
                var syncState = new UserSyncState(user.User.Id);
                syncState.ApplyPush(1, cells, DateTime.UtcNow);
                context.UserSyncStates.Add(syncState);
                var blobState = new UserBlobState(user.User.Id);
                blobState.TryReserve(blobs, long.MaxValue);
                context.UserBlobStates.Add(blobState);
            }

            await context.SaveChangesAsync();
        });

        // Act

        var actual = await GetStorageAsync(signIn.Token);

        // Assert

        actual.SyncCells.UsedInBytes.Should().Be(30);
        actual.Blobs.UsedInBytes.Should().Be(400);
    }

    [TestMethod]
    public async Task GetStorage_NotSignedIn_ReturnsUnauthorized()
    {
        // Act

        var actual = await HttpClient.GetAsync(Uri);

        // Assert

        actual.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<UserStorageDto> GetStorageAsync(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await HttpClient.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<UserStorageDto>())!;
    }
}
