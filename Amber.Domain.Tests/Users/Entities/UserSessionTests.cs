using Amber.Domain.Users.Entities;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Tests.Users.Entities;

[TestClass]
public class UserSessionTests
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(60);
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    [TestMethod]
    public void TryRotate_CurrentToken_ReturnsNewTokenAndSlidesExpiry()
    {
        // Arrange

        var (session, token) = UserSession.Start(Guid.NewGuid(), Now, Lifetime);
        var later = Now.AddDays(1);

        // Act

        var rotated = session.TryRotate(token, later, Lifetime, out var newToken);

        // Assert

        rotated.Should().BeTrue();
        newToken.Should().NotBe(token);
        newToken!.SessionId.Should().Be(session.Id);
        session.ExpiresAt.Should().Be(later + Lifetime);
        session.RevokedAt.Should().BeNull();
    }

    [TestMethod]
    public void TryRotate_ReplacedTokenAfterGracePeriod_RevokesSession()
    {
        // Arrange

        var (session, token) = UserSession.Start(Guid.NewGuid(), Now, Lifetime);
        session.TryRotate(token, Now, Lifetime, out var newToken);
        var later = Now + UserSession.RetryGracePeriod + TimeSpan.FromSeconds(1);

        // Act

        var rotated = session.TryRotate(token, later, Lifetime, out _);

        // Assert

        rotated.Should().BeFalse();
        session.RevokedAt.Should().Be(later);
        session.TryRotate(newToken!, later, Lifetime, out _).Should().BeFalse();
    }

    [TestMethod]
    public void TryRotate_ReplacedTokenWithinGracePeriod_ReplacesTheTokenItIssued()
    {
        // Arrange

        var (session, token) = UserSession.Start(Guid.NewGuid(), Now, Lifetime);
        session.TryRotate(token, Now, Lifetime, out var lostToken);
        var retryAt = Now.AddSeconds(10);

        // Act

        var rotated = session.TryRotate(token, retryAt, Lifetime, out var retriedToken);

        // Assert

        rotated.Should().BeTrue();
        session.RevokedAt.Should().BeNull();
        session.RefreshTokenHash.Should().Be(retriedToken!.Hash());
        session.RefreshTokenHash.Should().NotBe(lostToken!.Hash());
    }

    [TestMethod]
    public void TryRotate_UnknownSecret_RevokesSession()
    {
        // Arrange

        var (session, _) = UserSession.Start(Guid.NewGuid(), Now, Lifetime);
        var forged = RefreshToken.Generate(session.Id);

        // Act

        var rotated = session.TryRotate(forged, Now, Lifetime, out _);

        // Assert

        rotated.Should().BeFalse();
        session.RevokedAt.Should().Be(Now);
    }

    [TestMethod]
    public void TryRotate_ExpiredSession_ReturnsFalseWithoutRevoking()
    {
        // Arrange

        var (session, token) = UserSession.Start(Guid.NewGuid(), Now, Lifetime);
        var afterExpiry = Now + Lifetime;

        // Act

        var rotated = session.TryRotate(token, afterExpiry, Lifetime, out _);

        // Assert

        rotated.Should().BeFalse();
        session.RevokedAt.Should().BeNull();
    }

    [TestMethod]
    public void TryRotate_RevokedSession_ReturnsFalse()
    {
        // Arrange

        var (session, token) = UserSession.Start(Guid.NewGuid(), Now, Lifetime);
        session.Revoke(Now);

        // Act

        var rotated = session.TryRotate(token, Now, Lifetime, out _);

        // Assert

        rotated.Should().BeFalse();
    }
}
