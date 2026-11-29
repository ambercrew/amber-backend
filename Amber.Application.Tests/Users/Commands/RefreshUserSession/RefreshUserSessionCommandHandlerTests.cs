using Amber.Application.Users.Commands.RefreshUserSession;
using Amber.Domain.Users.Configurations;
using Amber.Domain.Users.Entities;
using Amber.Infrastructure.Users.Repositories;
using Amber.TestUtils;
using Amber.TestUtils.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Amber.Application.Tests.Users.Commands.RefreshUserSession;

[TestClass]
public class RefreshUserSessionCommandHandlerTests : RepositoryTestBase
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(60);

    private RefreshUserSessionCommandHandler _handler = null!;
    private UserRepository _userRepository = null!;
    private UserSessionRepository _userSessionRepository = null!;

    [TestInitialize]
    public void Initialize()
    {
        _userRepository = new UserRepository(AmberContext);
        _userSessionRepository = new UserSessionRepository(AmberContext);
        _handler = new RefreshUserSessionCommandHandler(
            _userSessionRepository,
            _userRepository,
            new UserSessionConfiguration { RefreshTokenExpiryInDays = 60 },
            Substitute.For<ILogger<RefreshUserSessionCommandHandler>>()
        );
    }

    [TestMethod]
    public async Task HandleAsync_MalformedToken_ThrowsInvalidRefreshTokenException()
    {
        // Arrange

        var command = new RefreshUserSessionCommand("not-a-token");

        // Act & Assert

        await _handler
            .Invoking(h => h.HandleAsync(command))
            .Should()
            .ThrowExactlyAsync<InvalidRefreshTokenException>();
    }

    [TestMethod]
    public async Task HandleAsync_CurrentToken_ReturnsRotatedSession()
    {
        // Arrange

        var user = UserTestUtils.CreateUser(
            "test-user",
            signOutDate: DateTime.UtcNow.AddMinutes(-5)
        );
        await _userRepository.AddAsync(user);
        var (session, token) = UserSession.Start(user.Id, DateTime.UtcNow, Lifetime);
        await _userSessionRepository.AddAsync(session);
        await _userSessionRepository.SaveChangesAsync();

        // Act

        var actual = await _handler.HandleAsync(new RefreshUserSessionCommand(token.ToString()));

        // Assert

        actual.User.Id.Should().Be(user.Id);
        actual.Session.SessionId.Should().Be(session.Id);
        actual.Session.RefreshToken.Should().NotBe(token.ToString());
    }

    [TestMethod]
    public async Task HandleAsync_SessionStartedBeforeSignOut_ThrowsAndRevokesSession()
    {
        // Arrange

        var user = UserTestUtils.CreateUser("test-user", signOutDate: DateTime.UtcNow);
        await _userRepository.AddAsync(user);
        var (session, token) = UserSession.Start(user.Id, DateTime.UtcNow.AddMinutes(-5), Lifetime);
        await _userSessionRepository.AddAsync(session);
        await _userSessionRepository.SaveChangesAsync();

        // Act & Assert

        await _handler
            .Invoking(h => h.HandleAsync(new RefreshUserSessionCommand(token.ToString())))
            .Should()
            .ThrowExactlyAsync<InvalidRefreshTokenException>();
        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.RevokedAt.Should().NotBeNull();
    }

    [TestMethod]
    public async Task HandleAsync_ReusedToken_ThrowsAndRevokesSession()
    {
        // Arrange

        var user = UserTestUtils.CreateUser(
            "test-user",
            signOutDate: DateTime.UtcNow.AddMinutes(-5)
        );
        await _userRepository.AddAsync(user);
        var (session, oldToken) = UserSession.Start(user.Id, DateTime.UtcNow, Lifetime);
        await _userSessionRepository.AddAsync(session);
        await _userSessionRepository.SaveChangesAsync();
        var rotated = await _handler.HandleAsync(
            new RefreshUserSessionCommand(oldToken.ToString())
        );
        await _handler.HandleAsync(new RefreshUserSessionCommand(rotated.Session.RefreshToken));

        // Act & Assert

        await _handler
            .Invoking(h => h.HandleAsync(new RefreshUserSessionCommand(oldToken.ToString())))
            .Should()
            .ThrowExactlyAsync<InvalidRefreshTokenException>();
        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.RevokedAt.Should().NotBeNull();
    }
}
