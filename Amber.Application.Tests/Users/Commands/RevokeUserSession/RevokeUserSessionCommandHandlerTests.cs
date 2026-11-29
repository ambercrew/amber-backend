using Amber.Application.Users.Commands.RevokeUserSession;
using Amber.Domain.Users.Entities;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Users.Repositories;
using Amber.TestUtils;
using Amber.TestUtils.Users;
using Microsoft.EntityFrameworkCore;

namespace Amber.Application.Tests.Users.Commands.RevokeUserSession;

[TestClass]
public class RevokeUserSessionCommandHandlerTests : RepositoryTestBase
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(60);

    private RevokeUserSessionCommandHandler _handler = null!;
    private UserSessionRepository _userSessionRepository = null!;

    [TestInitialize]
    public void Initialize()
    {
        _userSessionRepository = new UserSessionRepository(AmberContext);
        _handler = new RevokeUserSessionCommandHandler(_userSessionRepository);
    }

    [TestMethod]
    public async Task HandleAsync_SessionRotatedConcurrently_RevokesSession()
    {
        // Arrange

        var session = await AddSessionAsync();
        var otherHash = RefreshToken.Generate(session.Id).Hash();
        await AmberContext
            .UserSessions.Where(s => s.Id == session.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.RefreshTokenHash, otherHash));

        // Act

        await _handler.HandleAsync(new RevokeUserSessionCommand(session.UserId, session.Id));

        // Assert

        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.RevokedAt.Should().NotBeNull();
    }

    [TestMethod]
    public async Task HandleAsync_SessionOfOtherUser_DoesNotRevokeSession()
    {
        // Arrange

        var session = await AddSessionAsync();

        // Act

        await _handler.HandleAsync(new RevokeUserSessionCommand(Guid.NewGuid(), session.Id));

        // Assert

        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.RevokedAt.Should().BeNull();
    }

    private async Task<UserSession> AddSessionAsync()
    {
        var user = UserTestUtils.CreateUser("test-user");
        await AmberContext.Users.AddAsync(user);
        var (session, _) = UserSession.Start(user.Id, DateTime.UtcNow, Lifetime);
        await _userSessionRepository.AddAsync(session);
        await _userSessionRepository.SaveChangesAsync();
        return session;
    }
}
