using Amber.Domain.Users.Entities;
using Amber.Domain.Users.Services;
using Amber.Infrastructure.Users.Repositories;
using Amber.TestUtils;
using Amber.TestUtils.Users;
using Microsoft.EntityFrameworkCore;

namespace Amber.Domain.Tests.Users.Services;

[TestClass]
public class UserSignOutServiceTests : RepositoryTestBase
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(75);

    private UserSignOutService _service = null!;
    private UserRepository _userRepository = null!;
    private UserSessionRepository _userSessionRepository = null!;

    [TestInitialize]
    public void Initialize()
    {
        _userRepository = new UserRepository(AmberContext);
        _userSessionRepository = new UserSessionRepository(AmberContext);
        _service = new UserSignOutService(_userSessionRepository);
    }

    [TestMethod]
    public async Task SignOutEverywhereAsync_UserWithSessions_MovesSignOutDateAndRevokesUsersSessions()
    {
        // Arrange

        var user = await AddUserAsync("test-user");
        var otherUser = await AddUserAsync("other-user");
        var (first, _) = UserSession.Start(user.Id, DateTime.UtcNow, Lifetime);
        var (second, _) = UserSession.Start(user.Id, DateTime.UtcNow, Lifetime);
        var (otherSession, _) = UserSession.Start(otherUser.Id, DateTime.UtcNow, Lifetime);
        await _userSessionRepository.AddAsync(first);
        await _userSessionRepository.AddAsync(second);
        await _userSessionRepository.AddAsync(otherSession);
        await _userSessionRepository.SaveChangesAsync();
        var before = DateTime.UtcNow;

        // Act

        await _service.SignOutEverywhereAsync(user);

        // Assert

        var storedUser = await AmberContext.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        storedUser.SignOutDate.Should().BeOnOrAfter(before);
        var sessions = await AmberContext.UserSessions.AsNoTracking().ToListAsync();
        sessions.Where(s => s.UserId == user.Id).Should().OnlyContain(s => s.RevokedAt != null);
        sessions.Single(s => s.Id == otherSession.Id).RevokedAt.Should().BeNull();
    }

    [TestMethod]
    public async Task SignOutEverywhereAsync_SessionRotatedWhileSigningOut_RevokesSessionAndMovesSignOutDatePastRotation()
    {
        // Arrange

        var user = await AddUserAsync("test-user");
        var (session, _) = UserSession.Start(user.Id, DateTime.UtcNow, Lifetime);
        await _userSessionRepository.AddAsync(session);
        await _userSessionRepository.SaveChangesAsync();
        // Once the sessions are loaded, a refresh rotates one and stamps its token at this time.
        var rotationIssuedAt = DateTime.MinValue;
        AmberContext.SavingChanges += RotateOnce;

        void RotateOnce(object? sender, SavingChangesEventArgs e)
        {
            AmberContext.SavingChanges -= RotateOnce;
            rotationIssuedAt = DateTime.UtcNow;
            AmberContext
                .UserSessions.Where(s => s.Id == session.Id)
                .ExecuteUpdate(setters =>
                    setters.SetProperty(s => s.RefreshTokenHash, new string('a', 64))
                );
        }

        // Act

        await _service.SignOutEverywhereAsync(user);

        // Assert

        var storedUser = await AmberContext.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        storedUser.SignOutDate.Should().BeAfter(rotationIssuedAt);
        var storedSession = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        storedSession.RevokedAt.Should().NotBeNull();
        storedSession.RefreshTokenHash.Should().Be(new string('a', 64));
    }

    private async Task<User> AddUserAsync(string username)
    {
        var user = UserTestUtils.CreateUser(username);
        await _userRepository.AddAsync(user);
        await _userRepository.SaveChangesAsync();
        return user;
    }
}
