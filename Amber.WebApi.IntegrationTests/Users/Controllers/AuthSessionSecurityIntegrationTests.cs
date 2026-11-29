using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Amber.Application.Users.Commands.UpdatePassword;
using Amber.WebApi.Configurations;
using Amber.WebApi.Users;
using Amber.WebApi.Users.Dto;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Amber.WebApi.IntegrationTests.Users.Controllers;

/// <summary>Attempts to get around session security, which must all fail.</summary>
[TestClass]
public class AuthSessionSecurityIntegrationTests : AuthSessionIntegrationTestBase
{
    [TestMethod]
    public async Task Refresh_ReplacedTokenRetriedAfterGracePeriod_RevokesSession()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);
        var rotated = await ReadAsync(await RefreshAsync(signIn.RefreshToken!));
        await WithDatabaseAsync(db =>
            db.UserSessions.ExecuteUpdateAsync(setters =>
                setters.SetProperty(s => s.RotatedAt, DateTime.UtcNow.AddMinutes(-2))
            )
        );

        // Act

        var reuse = await RefreshAsync(signIn.RefreshToken!);

        // Assert

        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await RefreshAsync(rotated.RefreshToken!))
            .StatusCode.Should()
            .Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task Refresh_SessionIdWithGuessedSecret_RejectsAndRevokesSession()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);
        var guessed = $"{SessionIdOf(signIn).Value:N}.guessed-secret";

        // Act

        var response = await RefreshAsync(guessed);

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await RefreshAsync(signIn.RefreshToken!))
            .StatusCode.Should()
            .Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("no-separator")]
    [DataRow("not-a-guid.secret")]
    [DataRow("0123456789abcdef0123456789abcdef.")]
    [DataRow("0123456789abcdef0123456789abcdef.unknown-session")]
    public async Task Refresh_MalformedOrUnknownToken_ReturnsUnauthorized(string refreshToken)
    {
        // Arrange

        await SignUpAsync();

        // Act

        var response = await RefreshAsync(refreshToken);

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task Refresh_AccessTokenAsRefreshToken_ReturnsUnauthorized()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);

        // Act

        var response = await RefreshAsync(signIn.Token);

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task GetUser_RefreshTokenAsAccessToken_ReturnsUnauthorized()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);

        // Act

        var status = await GetUserAsync(signIn.RefreshToken!);

        // Assert

        status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task GetUser_SessionClaimPointedAtOtherSession_ReturnsUnauthorized()
    {
        // Arrange

        var username = await SignUpAsync();
        var device = await SignInAsync(username);
        var active = await SignInAsync(username);
        var tampered = WithClaim(
            device.Token,
            JwtTokenService.SessionIdClaimType,
            SessionIdOf(active).ToString()
        );

        // Act

        var status = await GetUserAsync(tampered);

        // Assert

        status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task GetUser_SessionClaimRemovedToPassAsLegacyToken_ReturnsUnauthorized()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);
        var tampered = WithoutClaim(signIn.Token, JwtTokenService.SessionIdClaimType);

        // Act

        var status = await GetUserAsync(tampered);

        // Assert

        status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task GetUser_UnsignedToken_ReturnsUnauthorized()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);
        var payload = signIn.Token.Split('.')[1];
        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");

        // Act

        var status = await GetUserAsync($"{header}.{payload}.");

        // Assert

        status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task Refresh_ExpiredSession_ReturnsUnauthorized()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);
        await WithDatabaseAsync(db =>
            db.UserSessions.ExecuteUpdateAsync(setters =>
                setters.SetProperty(s => s.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))
            )
        );

        // Act

        var response = await RefreshAsync(signIn.RefreshToken!);

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task GetUser_ValidlySignedTokenWithoutSession_ReturnsUnauthorized()
    {
        // Arrange

        var username = await SignUpAsync();
        var signIn = await SignInAsync(username);
        await using var scope = Factory.Services.CreateAsyncScope();
        var jwtConfiguration = scope.ServiceProvider.GetRequiredService<JwtConfiguration>();
        // As the long-lived tokens of old clients look: everything but a session.
        var oldClientToken = new JwtSecurityTokenHandler().WriteToken(
            new JwtSecurityToken(
                issuer: jwtConfiguration.Issuer,
                audience: jwtConfiguration.Audience,
                claims:
                [
                    new Claim(ClaimTypes.NameIdentifier, signIn.User.Id.ToString()),
                    new Claim(ClaimTypes.Name, signIn.User.Username),
                    new Claim(JwtTokenService.IssuedAtClaimType, DateTime.UtcNow.ToString("o")),
                ],
                expires: DateTime.UtcNow.AddDays(60),
                signingCredentials: new SigningCredentials(
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtConfiguration.SecretKey)),
                    SecurityAlgorithms.HmacSha256
                )
            )
        );

        // Act

        var status = await GetUserAsync(oldClientToken);

        // Assert

        status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task GetUser_TokenIssuedRightBeforeSignOutAll_ReturnsUnauthorized()
    {
        // Arrange

        var username = await SignUpAsync();
        var device = await SignInAsync(username);
        var otherDevice = await SignInAsync(username);

        // Act

        await PostAuthorizedAsync("/api/v1/auth/sign-out-all", device.Token);

        // Assert

        (await GetUserAsync(otherDevice.Token)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task GetUser_RefreshedTokenOutlivesSignOutAllByClockSkew_ReturnsUnauthorized()
    {
        // Arrange

        var username = await SignUpAsync();
        var device = await SignInAsync(username);
        var refreshed = await ReadAsync(await RefreshAsync(device.RefreshToken!));
        await PostAuthorizedAsync("/api/v1/auth/sign-out-all", refreshed.Token);

        // Act

        // The sign-out ran on an instance whose clock lags, so its date is earlier than the
        // refreshed token's issue time and the date check alone would let the token through.
        await WithDatabaseAsync(async context =>
        {
            var user = await context.Users.SingleAsync(u => u.Username.Value == username);
            user.SignOutDate = DateTime.UtcNow.AddMinutes(-1);
            await context.SaveChangesAsync();
        });

        // Assert

        (await GetUserAsync(refreshed.Token)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [TestMethod]
    public async Task Refresh_RepeatedGuesses_RateLimited()
    {
        // Arrange

        Restart(
            new Dictionary<string, string?>
            {
                ["SessionRateLimiterConfiguration:TokenLimit"] = "3",
                ["SessionRateLimiterConfiguration:TokensPerPeriod"] = "3",
                ["SessionRateLimiterConfiguration:QueueLimit"] = "0",
            }
        );
        for (var i = 0; i < 3; i++)
        {
            await RefreshAsync($"0123456789abcdef0123456789abcdef.guess-{i}");
        }

        // Act

        var response = await RefreshAsync("0123456789abcdef0123456789abcdef.guess-3");

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    /// <summary>Changes a claim without re-signing, as an attacker without the key would.</summary>
    private static string WithClaim(string jwt, string claim, string value) =>
        EditPayload(jwt, payload => payload[claim] = value);

    private static string WithoutClaim(string jwt, string claim) =>
        EditPayload(jwt, payload => payload.Remove(claim));

    private static string EditPayload(string jwt, Action<JsonObject> edit)
    {
        var parts = jwt.Split('.');
        var payload = JsonNode.Parse(Base64UrlEncoder.Decode(parts[1]))!.AsObject();
        edit(payload);
        parts[1] = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(payload.ToJsonString()));
        return string.Join('.', parts);
    }
}
