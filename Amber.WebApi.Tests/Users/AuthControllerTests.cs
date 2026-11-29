using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Amber.Application.Queries.AreCredentialsValid;
using Amber.Application.Users.Commands.ResendEmailVerificationCode;
using Amber.Application.Users.Commands.RevokeUserSession;
using Amber.Application.Users.Commands.SignUpUser;
using Amber.Application.Users.Commands.StartUserSession;
using Amber.Application.Users.Commands.UpdatePassword;
using Amber.Application.Users.Commands.VerifyUserEmail;
using Amber.Application.Users.Dto;
using Amber.Application.Users.Queries.AreCredentialsValid;
using Amber.Application.Users.Queries.GetUserByUsername;
using Amber.Domain.Users.ValueObjects;
using Amber.TestUtils.Users;
using Amber.WebApi.Configurations;
using Amber.WebApi.Exceptions;
using Amber.WebApi.Users;
using Amber.WebApi.Users.Dto;
using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging;
using NSubstitute.ExceptionExtensions;

namespace Amber.WebApi.Tests.Users;

[TestClass]
public class AuthControllerTests
{
    private MockHttpContext _mockHttpContext = null!;
    private ICommandMediator _commandMediator = null!;
    private IQueryMediator _queryMediator = null!;
    private AuthController _controller = null!;

    [TestInitialize]
    public void Initialize()
    {
        _commandMediator = Substitute.For<ICommandMediator>();
        _queryMediator = Substitute.For<IQueryMediator>();
        var jwtConfiguration = new JwtConfiguration
        {
            SecretKey = "unit-test-secret-key-unit-test-secret-key",
            Issuer = "Amber.Tests",
            Audience = "Amber.Tests",
            AccessTokenExpiryInMinutes = 15,
        };
        var jwtTokenService = new JwtTokenService(jwtConfiguration);
        _controller = new(
            Substitute.For<ILogger<AuthController>>(),
            _commandMediator,
            _queryMediator,
            jwtTokenService
        );
        _mockHttpContext = new();
        _mockHttpContext.Request.Headers.Returns(
            new HeaderDictionary { [Constants.Headers.SupportsRefreshTokens] = "true" }
        );
        _controller.ControllerContext.HttpContext = _mockHttpContext;
        _commandMediator
            .SendAsync(Arg.Any<StartUserSessionCommand>())
            .Returns(new UserSessionDto(SessionId, "session-refresh-token"));
    }

    private static readonly UserSessionId SessionId = UserSessionId.New();

    [TestMethod]
    public async Task SignInAsync_ClientWithoutRefreshTokenSupport_ThrowsClientUpgradeRequiredException()
    {
        // Arrange

        _mockHttpContext.Request.Headers.Returns(new HeaderDictionary());
        var input = new SignInDto("test-user", "testPassword123");

        // Act & Assert

        await _controller
            .Invoking(c => c.SignInAsync(input))
            .Should()
            .ThrowExactlyAsync<ClientUpgradeRequiredException>();
    }

    [TestMethod]
    public async Task SignInAsync_InvalidCredentials_ReturnedUnauthorized()
    {
        // Arrange

        var input = new SignInDto("username", "testPassword123");
        _queryMediator.QueryAsync(new AreCredentialsValidQuery(input)).Returns(false);

        // Act

        var actual = (IStatusCodeActionResult)await _controller.SignInAsync(input);

        // Assert

        actual.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [TestMethod]
    public async Task SignInAsync_ValidCredentials_AuthorizedRequest()
    {
        // Arrange

        var input = new SignInDto("test-user", "testPassword123");
        _queryMediator.QueryAsync(new AreCredentialsValidQuery(input)).Returns(true);

        var user = UserTestUtils.CreateUser(input.Username);

        _queryMediator
            .QueryAsync(new GetUserByUsernameQuery(new Username(input.Username)))
            .Returns(UserInformationDto.FromUser(user));

        // Act

        var actual = (OkObjectResult)await _controller.SignInAsync(input);

        // Assert

        actual.StatusCode.Should().Be(StatusCodes.Status200OK);
        var response = (SignInResponseDto)actual.Value!;
        response.User.Should().Be(UserInformationDto.FromUser(user));
        response.RefreshToken.Should().Be("session-refresh-token");
        ValidateToken(response.Token, "test-user", user.Id);
    }

    [TestMethod]
    public async Task SignUpAsync_ValidInput_UserSignedUp()
    {
        // Arrange

        var input = new SignUpDto(
            "test-user",
            "testPassword123",
            "email@test.com",
            "first name",
            "last name"
        );
        var user = UserTestUtils.CreateUser(input.Username);

        _commandMediator
            .SendAsync(new SignUpUserCommand(input))
            .Returns(UserInformationDto.FromUser(user));

        // Act

        var actual = (OkObjectResult)await _controller.SignUpAsync(input);

        // Assert

        actual.StatusCode.Should().Be(StatusCodes.Status200OK);
        var response = (SignInResponseDto)actual.Value!;
        response.User.Should().Be(UserInformationDto.FromUser(user));
        ValidateToken(response.Token, "test-user", user.Id);

        await _commandMediator.Received().SendAsync(new SignUpUserCommand(input));
    }

    [TestMethod]
    public async Task UpdatePasswordAsync_ValidInput_UpdatedPassword()
    {
        // Arrange

        var input = new UpdatePasswordDto("oldPassword123", "newPassword123");
        var user = UserTestUtils.CreateUser("test-user");
        _commandMediator
            .SendAsync(new UpdatePasswordCommand(input, user.Username))
            .Returns(UserInformationDto.FromUser(user));
        _mockHttpContext.SetupSignedUser(user.Username, sessionId: UserSessionId.New());

        // Act

        var actual = (OkObjectResult)await _controller.UpdatePasswordAsync(input);

        // Assert

        actual.StatusCode.Should().Be(StatusCodes.Status200OK);
        var response = (SignInResponseDto)actual.Value!;
        ValidateToken(response.Token, "test-user", user.Id);

        await _commandMediator
            .Received()
            .SendAsync(new UpdatePasswordCommand(input, user.Username));
    }

    [TestMethod]
    public async Task VerifyUserEmailAsync_ValidInput_VerifiedUser()
    {
        // Arrange

        var input = new VerifyEmailDto("12345678");
        var issuedAt = DateTime.UtcNow.AddMinutes(-5);

        _mockHttpContext.SetupSignedUser(
            new Username("test-user"),
            sessionId: SessionId,
            issuedAt: issuedAt
        );

        var user = UserTestUtils.CreateUser("test-user", isEmailVerified: true);
        _queryMediator
            .QueryAsync(new GetUserByUsernameQuery(user.Username))
            .Returns(UserInformationDto.FromUser(user));

        // Act

        var actual = (OkObjectResult)await _controller.VerifyUserEmailAsync(input);

        // Assert

        actual.StatusCode.Should().Be(StatusCodes.Status200OK);
        var response = (SignInResponseDto)actual.Value!;
        ValidateToken(response.Token, "test-user", user.Id, true);
        response.RefreshToken.Should().BeNull();
        var issuedAtClaim = new JwtSecurityTokenHandler()
            .ReadJwtToken(response.Token)
            .Claims.Single(c => c.Type == JwtTokenService.IssuedAtClaimType);
        issuedAtClaim.Value.Should().Be(issuedAt.ToString("o"));

        await _commandMediator
            .Received()
            .SendAsync(new VerifyUserEmailCommand(user.Username, input));
    }

    [TestMethod]
    public async Task VerifyUserEmailAsync_ExceptionThrown_DoesNotCatchException()
    {
        // Arrange

        VerifyEmailDto input = new("12345678");

        _mockHttpContext.SetupSignedUser(new Username("test-user"));

        var user = UserTestUtils.CreateUser("test-user", isEmailVerified: true);
        _queryMediator
            .QueryAsync(new GetUserByUsernameQuery(user.Username))
            .Returns(UserInformationDto.FromUser(user));

        _commandMediator
            .SendAsync(new VerifyUserEmailCommand(user.Username, input))
            .ThrowsAsync(new InvalidOperationException());

        // Act & Assert

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await _controller.VerifyUserEmailAsync(input);
        });
    }

    [TestMethod]
    public async Task ResendEmailVerificationCodeAsync_ValidInput_SentEmail()
    {
        // Arrange

        _mockHttpContext.SetupSignedUser(new Username("test-user"));

        // Act

        var actual = (IStatusCodeActionResult)await _controller.ResendEmailVerificationCodeAsync();

        // Assert

        actual.StatusCode.Should().Be(StatusCodes.Status200OK);
        await _commandMediator
            .Received()
            .SendAsync(new ResendEmailVerificationCodeCommand(new Username("test-user")));
    }

    [TestMethod]
    public async Task SignOutAsync_ValidInput_RevokesCallersSession()
    {
        // Arrange

        var userId = UserId.New();
        _mockHttpContext.SetupSignedUser(new Username("test-user"), userId, SessionId);

        // Act

        var actual = (IStatusCodeActionResult)await _controller.SignOutAsync();

        // Assert

        actual.StatusCode.Should().Be(StatusCodes.Status200OK);
        await _commandMediator
            .Received()
            .SendAsync(new RevokeUserSessionCommand(userId, SessionId));
    }

    private static void ValidateToken(
        string token,
        string username,
        UserId userId,
        bool isVerifiedUser = false
    )
    {
        var jwtToken = new JwtSecurityTokenHandler().ReadJwtToken(token);
        var claims = jwtToken.Claims;

        claims.Should().Contain(c => c.Type == ClaimTypes.Name && c.Value == username);
        claims
            .Should()
            .Contain(c => c.Type == ClaimTypes.NameIdentifier && c.Value == userId.ToString());
        claims.Should().Contain(c => c.Type == JwtTokenService.IssuedAtClaimType);

        if (isVerifiedUser)
        {
            claims
                .Should()
                .Contain(c => c.Type == ClaimTypes.Role && c.Value == Constants.Roles.VerifiedUser);
        }
        else
        {
            claims.Should().NotContain(c => c.Type == ClaimTypes.Role);
        }

        claims
            .Should()
            .Contain(c =>
                c.Type == JwtTokenService.SessionIdClaimType && c.Value == SessionId.ToString()
            );
        jwtToken.ValidTo.Should().BeBefore(DateTime.UtcNow.AddMinutes(16));
    }
}
