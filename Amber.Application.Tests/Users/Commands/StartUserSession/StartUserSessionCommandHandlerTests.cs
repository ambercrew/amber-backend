using Amber.Application.Users.Commands.StartUserSession;
using Amber.Domain.Users.Configurations;
using Amber.Domain.Users.Entities;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Users.Repositories;
using Amber.TestUtils;
using Amber.TestUtils.Users;
using Microsoft.EntityFrameworkCore;

namespace Amber.Application.Tests.Users.Commands.StartUserSession;

[TestClass]
public class StartUserSessionCommandHandlerTests : RepositoryTestBase
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(60);

    private StartUserSessionCommandHandler _handler = null!;
    private UserSessionRepository _userSessionRepository = null!;

    [TestInitialize]
    public void Initialize()
    {
        _userSessionRepository = new UserSessionRepository(AmberContext);
        _handler = new StartUserSessionCommandHandler(
            _userSessionRepository,
            new UserSessionConfiguration { RefreshTokenExpiryInDays = 60 }
        );
    }

    [TestMethod]
    public async Task HandleAsync_NewSession_StoresSessionMatchingReturnedToken()
    {
        // Arrange

        var user = await AddUserAsync("test-user");
        var before = DateTime.UtcNow;

        // Act

        var actual = await _handler.HandleAsync(new StartUserSessionCommand(user.Id));

        // Assert

        RefreshToken.TryParse(actual.RefreshToken, out var token).Should().BeTrue();
        token!.SessionId.Should().Be(actual.SessionId);
        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.Id.Should().Be(actual.SessionId);
        stored.UserId.Should().Be(user.Id);
        stored.RefreshTokenHash.Should().Be(token.Hash());
        stored.ExpiresAt.Should().BeOnOrAfter(before + Lifetime);
    }

    [TestMethod]
    public async Task HandleAsync_UserHasRevokedExpiredAndActiveSessions_DeletesOnlyStaleSessions()
    {
        // Arrange

        var user = await AddUserAsync("test-user");
        var now = DateTime.UtcNow;
        var (revoked, _) = UserSession.Start(user.Id, now, Lifetime);
        revoked.Revoke(now);
        var (expired, _) = UserSession.Start(
            user.Id,
            now - Lifetime - TimeSpan.FromDays(1),
            Lifetime
        );
        var (active, _) = UserSession.Start(user.Id, now, Lifetime);
        await AddSessionsAsync(revoked, expired, active);

        // Act

        var actual = await _handler.HandleAsync(new StartUserSessionCommand(user.Id));

        // Assert

        var storedIds = await AmberContext.UserSessions.Select(s => s.Id).ToListAsync();
        storedIds.Should().BeEquivalentTo([active.Id, actual.SessionId]);
    }

    [TestMethod]
    public async Task HandleAsync_OtherUserHasStaleSession_KeepsOtherUsersSession()
    {
        // Arrange

        var user = await AddUserAsync("test-user");
        var otherUser = await AddUserAsync("other-user");
        var (otherSession, _) = UserSession.Start(otherUser.Id, DateTime.UtcNow, Lifetime);
        otherSession.Revoke(DateTime.UtcNow);
        await AddSessionsAsync(otherSession);

        // Act

        await _handler.HandleAsync(new StartUserSessionCommand(user.Id));

        // Assert

        var stored = await AmberContext.UserSessions.AnyAsync(s => s.Id == otherSession.Id);
        stored.Should().BeTrue();
    }

    [TestMethod]
    public async Task HandleAsync_StaleSessionDeletedConcurrently_StartsSession()
    {
        // Arrange

        var user = await AddUserAsync("test-user");
        var (revoked, _) = UserSession.Start(user.Id, DateTime.UtcNow, Lifetime);
        revoked.Revoke(DateTime.UtcNow);
        await AddSessionsAsync(revoked);
        // Another sign-in deletes the stale row after this one loaded it.
        AmberContext.SavingChanges += (_, _) =>
            AmberContext.UserSessions.Where(s => s.Id == revoked.Id).ExecuteDelete();

        // Act

        var actual = await _handler.HandleAsync(new StartUserSessionCommand(user.Id));

        // Assert

        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.Id.Should().Be(actual.SessionId);
    }

    private async Task<User> AddUserAsync(string username)
    {
        var user = UserTestUtils.CreateUser(username);
        await AmberContext.Users.AddAsync(user);
        await AmberContext.SaveChangesAsync();
        return user;
    }

    private async Task AddSessionsAsync(params UserSession[] sessions)
    {
        foreach (var session in sessions)
        {
            await _userSessionRepository.AddAsync(session);
        }
        await _userSessionRepository.SaveChangesAsync();
    }
}
