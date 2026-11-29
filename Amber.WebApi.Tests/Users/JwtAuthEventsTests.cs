using System.Security.Claims;
using Amber.Domain.Users.Repositories;
using Amber.Domain.Users.ValueObjects;
using Amber.WebApi.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging;

namespace Amber.WebApi.Tests.Users;

[TestClass]
public class JwtAuthEventsTests
{
    private static readonly UserId UserId = UserId.New();
    private static readonly UserSessionId SessionId = UserSessionId.New();

    private IUserSessionRepository _userSessionRepository = null!;
    private MockHttpContext _mockHttpContext = null!;
    private JwtAuthEvents _jwtAuthEvents = null!;

    [TestInitialize]
    public void Initialize()
    {
        _userSessionRepository = Substitute.For<IUserSessionRepository>();
        _mockHttpContext = new();
        _jwtAuthEvents = new(_userSessionRepository, Substitute.For<ILogger<JwtAuthEvents>>());
    }

    private void ArrangeSession(
        DateTime? signOutDate = null,
        DateTime? revokedAt = null,
        string username = "test-user"
    ) =>
        _userSessionRepository
            .GetAuthStateIfExistsAsync(SessionId)
            .Returns(
                new SessionAuthState(
                    username,
                    signOutDate ?? DateTime.UtcNow.Subtract(TimeSpan.FromMinutes(5)),
                    revokedAt
                )
            );

    [TestMethod]
    public async Task TokenValidated_NoSessionClaim_RequestRejected()
    {
        // Arrange

        ArrangeSession();
        var context = CreateContext("test-user", DateTime.UtcNow, hasSession: false);

        // Act

        await _jwtAuthEvents.TokenValidated(context);

        // Assert

        context.Result!.Failure.Should().NotBeNull();
    }

    [TestMethod]
    public async Task TokenValidated_SessionDoesNotExist_RequestRejected()
    {
        // Arrange

        var context = CreateContext("test-user", DateTime.UtcNow);
        _userSessionRepository
            .GetAuthStateIfExistsAsync(SessionId)
            .Returns((SessionAuthState?)null);

        // Act

        await _jwtAuthEvents.TokenValidated(context);

        // Assert

        context.Result!.Failure.Should().NotBeNull();
    }

    [TestMethod]
    public async Task TokenValidated_SessionRevoked_RequestRejected()
    {
        // Arrange

        ArrangeSession(revokedAt: DateTime.UtcNow);
        var context = CreateContext("test-user", DateTime.UtcNow.Subtract(TimeSpan.FromMinutes(1)));

        // Act

        await _jwtAuthEvents.TokenValidated(context);

        // Assert

        context.Result!.Failure.Should().NotBeNull();
    }

    [TestMethod]
    public async Task TokenValidated_SessionOfOtherUser_RequestRejected()
    {
        // Arrange

        ArrangeSession(username: "other-user");
        var context = CreateContext("test-user", DateTime.UtcNow.Subtract(TimeSpan.FromMinutes(1)));

        // Act

        await _jwtAuthEvents.TokenValidated(context);

        // Assert

        context.Result!.Failure.Should().NotBeNull();
    }

    [TestMethod]
    public async Task TokenValidated_IssuedJustBeforeSignOut_RequestRejected()
    {
        // Arrange

        var signOutDate = DateTime.UtcNow;
        ArrangeSession(signOutDate);
        var context = CreateContext("test-user", signOutDate.AddMilliseconds(-1));

        // Act

        await _jwtAuthEvents.TokenValidated(context);

        // Assert

        context.Result!.Failure.Should().NotBeNull();
    }

    [TestMethod]
    public async Task TokenValidated_EmptyUsername_RequestRejected()
    {
        // Arrange

        var context = CreateContext();

        // Act

        await _jwtAuthEvents.TokenValidated(context);

        // Assert

        context.Result!.Failure.Should().NotBeNull();
    }

    [TestMethod]
    public async Task TokenValidated_NoIssuedDate_RequestRejected()
    {
        // Arrange

        ArrangeSession();
        var context = CreateContext("test-user");

        // Act

        await _jwtAuthEvents.TokenValidated(context);

        // Assert

        context.Result!.Failure.Should().NotBeNull();
    }

    [TestMethod]
    public async Task TokenValidated_IssuedDateIsLessThanSignOutDate_RequestRejected()
    {
        // Arrange

        ArrangeSession();
        var context = CreateContext(
            "test-user",
            DateTime.UtcNow.Subtract(TimeSpan.FromMinutes(10))
        );

        // Act

        await _jwtAuthEvents.TokenValidated(context);

        // Assert

        context.Result!.Failure.Should().NotBeNull();
    }

    [TestMethod]
    public async Task TokenValidated_ValidInput_RequestNotRejected()
    {
        // Arrange

        ArrangeSession();
        var context = CreateContext("test-user", DateTime.UtcNow.Subtract(TimeSpan.FromMinutes(1)));

        // Act

        await _jwtAuthEvents.TokenValidated(context);

        // Assert

        context.Result.Should().BeNull();
    }

    private TokenValidatedContext CreateContext(
        string username = "",
        DateTime? issuedAt = null,
        bool hasSession = true
    )
    {
        IList<Claim> claims =
        [
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.NameIdentifier, UserId.ToString()),
        ];

        if (hasSession)
        {
            claims.Add(new Claim(JwtTokenService.SessionIdClaimType, SessionId.ToString()));
        }

        if (issuedAt is not null)
        {
            claims.Add(new Claim(JwtTokenService.IssuedAtClaimType, issuedAt.Value.ToString("o")));
        }

        ClaimsIdentity claimsIdentity = new(claims, JwtBearerDefaults.AuthenticationScheme);
        ClaimsPrincipal principal = new(claimsIdentity);

        var scheme = new AuthenticationScheme(
            JwtBearerDefaults.AuthenticationScheme,
            null,
            typeof(JwtBearerHandler)
        );

        return new TokenValidatedContext(_mockHttpContext, scheme, new JwtBearerOptions())
        {
            Principal = principal,
        };
    }
}
