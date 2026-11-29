using Amber.Domain.Users.Entities;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Users.Repositories;
using Amber.TestUtils;
using Amber.TestUtils.Users;
using Microsoft.EntityFrameworkCore;

namespace Amber.Infrastructure.Tests.Users.Repositories;

[TestClass]
public class UserSessionRepositoryTests : RepositoryTestBase
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(60);

    private UserSessionRepository _userSessionRepository = null!;

    [TestInitialize]
    public void Initialize()
    {
        _userSessionRepository = new(AmberContext);
    }

    [TestMethod]
    public async Task TrySaveRotationAsync_SessionRotatedConcurrently_ReturnsFalseAndKeepsOtherRotation()
    {
        // Arrange

        var (session, token) = await AddSessionAsync();
        var otherHash = RotateConcurrently(session.Id);
        session.TryRotate(token, DateTime.UtcNow, Lifetime, out _);

        // Act

        var actual = await _userSessionRepository.TrySaveRotationAsync(session);

        // Assert

        actual.Should().BeFalse();
        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.RefreshTokenHash.Should().Be(otherHash);
    }

    [TestMethod]
    public async Task TrySaveRotationAsync_SessionRevokedConcurrently_ReturnsFalseAndKeepsRevoke()
    {
        // Arrange

        var (session, token) = await AddSessionAsync();
        var revokedAt = DateTime.UtcNow;
        AmberContext
            .UserSessions.Where(s => s.Id == session.Id)
            .ExecuteUpdate(setters => setters.SetProperty(s => s.RevokedAt, revokedAt));
        session.TryRotate(token, DateTime.UtcNow, Lifetime, out _);

        // Act

        var actual = await _userSessionRepository.TrySaveRotationAsync(session);

        // Assert

        actual.Should().BeFalse();
        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.RevokedAt.Should().Be(revokedAt);
        stored.RefreshTokenHash.Should().Be(token.Hash());
    }

    [TestMethod]
    public async Task TrySaveRotationAsync_NoConcurrentChange_ReturnsTrueAndSavesRotation()
    {
        // Arrange

        var (session, token) = await AddSessionAsync();
        session.TryRotate(token, DateTime.UtcNow, Lifetime, out var newToken);

        // Act

        var actual = await _userSessionRepository.TrySaveRotationAsync(session);

        // Assert

        actual.Should().BeTrue();
        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.RefreshTokenHash.Should().Be(newToken!.Hash());
    }

    [TestMethod]
    public async Task SaveChangesReapplyingOnConflictAsync_SessionRotatedConcurrently_ReappliesChangeOnRotatedSession()
    {
        // Arrange

        var (session, _) = await AddSessionAsync();
        var now = DateTime.UtcNow;
        session.Revoke(now);
        var otherHash = RotateConcurrently(session.Id);

        // Act

        await _userSessionRepository.SaveChangesReapplyingOnConflictAsync(s => s.Revoke(now));

        // Assert

        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.RevokedAt.Should().Be(now);
        stored.RefreshTokenHash.Should().Be(otherHash);
    }

    [TestMethod]
    public async Task SaveChangesReapplyingOnConflictAsync_RemovedSessionDeletedConcurrently_SavesOtherChanges()
    {
        // Arrange

        var (session, _) = await AddSessionAsync();
        _userSessionRepository.Remove(session);
        var (newSession, _) = UserSession.Start(session.UserId, DateTime.UtcNow, Lifetime);
        await _userSessionRepository.AddAsync(newSession);
        AmberContext.UserSessions.Where(s => s.Id == session.Id).ExecuteDelete();

        // Act

        await _userSessionRepository.SaveChangesReapplyingOnConflictAsync(
            _userSessionRepository.Remove
        );

        // Assert

        var stored = await AmberContext.UserSessions.AsNoTracking().SingleAsync();
        stored.Id.Should().Be(newSession.Id);
    }

    [TestMethod]
    public async Task GetAllForUserAsync_SessionsOfSeveralUsers_ReturnsOnlyTheUsersSessions()
    {
        // Arrange

        var (session, _) = await AddSessionAsync();
        var otherUser = UserTestUtils.CreateUser("other-user");
        await AmberContext.Users.AddAsync(otherUser);
        var (otherSession, _) = UserSession.Start(otherUser.Id, DateTime.UtcNow, Lifetime);
        await _userSessionRepository.AddAsync(otherSession);
        await _userSessionRepository.SaveChangesAsync();

        // Act

        var actual = await _userSessionRepository.GetAllForUserAsync(session.UserId);

        // Assert

        actual.Should().ContainSingle().Which.Id.Should().Be(session.Id);
    }

    [TestMethod]
    public async Task GetAuthStateIfExistsAsync_RevokedSession_ReturnsUserAndRevokeTime()
    {
        // Arrange

        var (session, _) = await AddSessionAsync();
        var revokedAt = DateTime.UtcNow;
        session.Revoke(revokedAt);
        await _userSessionRepository.SaveChangesAsync();

        // Act

        var actual = await _userSessionRepository.GetAuthStateIfExistsAsync(session.Id);

        // Assert

        actual.Should().NotBeNull();
        actual!.Username.Should().Be("test-user");
        actual.RevokedAt.Should().BeCloseTo(revokedAt, TimeSpan.FromMilliseconds(1));
    }

    [TestMethod]
    public async Task GetAuthStateIfExistsAsync_UnknownSession_ReturnsNull()
    {
        // Arrange

        await AddSessionAsync();

        // Act

        var actual = await _userSessionRepository.GetAuthStateIfExistsAsync(UserSessionId.New());

        // Assert

        actual.Should().BeNull();
    }

    private async Task<(UserSession Session, RefreshToken Token)> AddSessionAsync()
    {
        var user = UserTestUtils.CreateUser("test-user");
        await AmberContext.Users.AddAsync(user);
        var (session, token) = UserSession.Start(user.Id, DateTime.UtcNow, Lifetime);
        await _userSessionRepository.AddAsync(session);
        await _userSessionRepository.SaveChangesAsync();
        return (session, token);
    }

    /// <summary>Changes the stored token hash behind the tracked entity's back.</summary>
    private string RotateConcurrently(UserSessionId sessionId)
    {
        var otherHash = RefreshToken.Generate(sessionId).Hash();
        AmberContext
            .UserSessions.Where(s => s.Id == sessionId)
            .ExecuteUpdate(setters => setters.SetProperty(s => s.RefreshTokenHash, otherHash));
        return otherHash;
    }
}
