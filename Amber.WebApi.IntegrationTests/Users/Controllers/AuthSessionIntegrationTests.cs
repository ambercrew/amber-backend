using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Amber.Application.Queries.AreCredentialsValid;
using Amber.Application.Users.Commands.SignUpUser;
using Amber.Application.Users.Commands.UpdatePassword;
using Amber.WebApi.Users.Dto;
using Microsoft.EntityFrameworkCore;

namespace Amber.WebApi.IntegrationTests.Users.Controllers;

[TestClass]
public class AuthSessionIntegrationTests : AuthSessionIntegrationTestBase
{
    [TestMethod]
    public async Task SignIn_ClientWithoutRefreshTokenSupport_ReturnsUpgradeRequired()
    {
        // Arrange

        var username = await SignUpAsync();
        using var oldClient = Factory.CreateClient();

        // Act

        var response = await oldClient.PostAsJsonAsync(
            "/api/v1/auth/sign-in",
            new SignInDto(username, Password)
        );

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.UpgradeRequired);
    }

    [TestMethod]
    public async Task Refresh_CurrentRefreshToken_ReturnsWorkingTokens()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);

        // Act

        var response = await RefreshAsync(signIn.RefreshToken!);

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshed = await response.Content.ReadFromJsonAsync<SignInResponseDto>();
        refreshed!.RefreshToken.Should().NotBe(signIn.RefreshToken);
        (await GetUserAsync(refreshed.Token)).Should().Be(HttpStatusCode.OK);
    }

    [TestMethod]
    public async Task Refresh_ReusedRefreshToken_RevokesTheWholeSession()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);
        var second = await ReadAsync(await RefreshAsync(signIn.RefreshToken!));
        var third = await ReadAsync(await RefreshAsync(second.RefreshToken!));

        // Act

        var reuse = await RefreshAsync(signIn.RefreshToken!);

        // Assert

        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await RefreshAsync(third.RefreshToken!))
            .StatusCode.Should()
            .Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task SignOut_SessionToken_EndsOnlyThatSession()
    {
        // Arrange

        var username = await SignUpAsync();
        var signedOutDevice = await SignInAsync(username);
        var otherDevice = await SignInAsync(username);

        // Act

        var response = await PostAuthorizedAsync("/api/v1/auth/sign-out", signedOutDevice.Token);

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await RefreshAsync(signedOutDevice.RefreshToken!))
            .StatusCode.Should()
            .Be(HttpStatusCode.Unauthorized);
        (await GetUserAsync(signedOutDevice.Token)).Should().Be(HttpStatusCode.Unauthorized);
        (await GetUserAsync(otherDevice.Token)).Should().Be(HttpStatusCode.OK);
    }

    [TestMethod]
    public async Task SignOutAll_SessionToken_EndsEverySession()
    {
        // Arrange

        var username = await SignUpAsync();
        var device = await SignInAsync(username);
        var otherDevice = await SignInAsync(username);

        // Act

        var response = await PostAuthorizedAsync("/api/v1/auth/sign-out-all", device.Token);

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetUserAsync(otherDevice.Token)).Should().Be(HttpStatusCode.Unauthorized);
        (await RefreshAsync(otherDevice.RefreshToken!))
            .StatusCode.Should()
            .Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task UpdatePassword_SessionToken_EndsOtherSessionsAndKeepsCaller()
    {
        // Arrange

        var username = await SignUpAsync();
        var device = await SignInAsync(username);
        var otherDevice = await SignInAsync(username);

        // Act

        var response = await PostAuthorizedAsync(
            "/api/v1/auth/update-password",
            device.Token,
            new UpdatePasswordDto(Password, "NewPassword123")
        );

        // Assert

        var updated = await ReadAsync(response);
        updated.RefreshToken.Should().NotBeNull();
        (await GetUserAsync(updated.Token)).Should().Be(HttpStatusCode.OK);
        (await RefreshAsync(device.RefreshToken!))
            .StatusCode.Should()
            .Be(HttpStatusCode.Unauthorized);
        (await RefreshAsync(otherDevice.RefreshToken!))
            .StatusCode.Should()
            .Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task Refresh_ReplacedTokenRetriedWithinGracePeriod_ReturnsWorkingTokens()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);
        // The client never received this response, so it retries with the same token.
        await ReadAsync(await RefreshAsync(signIn.RefreshToken!));

        // Act

        var retry = await RefreshAsync(signIn.RefreshToken!);

        // Assert

        var retried = await ReadAsync(retry);
        (await GetUserAsync(retried.Token)).Should().Be(HttpStatusCode.OK);
        (await RefreshAsync(retried.RefreshToken!)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestMethod]
    public async Task SignIn_AfterSignOutAll_StartsWorkingSession()
    {
        // Arrange

        var username = await SignUpAsync();
        var device = await SignInAsync(username);
        await PostAuthorizedAsync("/api/v1/auth/sign-out-all", device.Token);

        // Act

        var signIn = await SignInAsync(username);

        // Assert

        (await GetUserAsync(signIn.Token)).Should().Be(HttpStatusCode.OK);
        (await RefreshAsync(signIn.RefreshToken!)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestMethod]
    public async Task SignIn_UserHasRevokedSession_DeletesRevokedSession()
    {
        // Arrange

        var username = await SignUpAsync();
        var signedOut = await SignInAsync(username);
        await PostAuthorizedAsync("/api/v1/auth/sign-out", signedOut.Token);

        // Act

        var signIn = await SignInAsync(username);

        // Assert

        await WithDatabaseAsync(async db =>
        {
            var sessionIds = await db.UserSessions.Select(s => s.Id).ToListAsync();
            sessionIds.Should().Contain(SessionIdOf(signIn));
            sessionIds.Should().NotContain(SessionIdOf(signedOut));
        });
    }

    [TestMethod]
    public async Task UpdatePassword_OtherDevice_RejectsItsAccessTokenAndOldPassword()
    {
        // Arrange

        var username = await SignUpAsync();
        var device = await SignInAsync(username);
        var otherDevice = await SignInAsync(username);

        // Act

        await PostAuthorizedAsync(
            "/api/v1/auth/update-password",
            device.Token,
            new UpdatePasswordDto(Password, "NewPassword123")
        );

        // Assert

        (await GetUserAsync(otherDevice.Token)).Should().Be(HttpStatusCode.Unauthorized);
        (await SignInStatusAsync(username, Password)).Should().Be(HttpStatusCode.Unauthorized);
        (await SignInStatusAsync(username, "NewPassword123")).Should().Be(HttpStatusCode.OK);
    }
}
