using System.Security.Claims;
using Amber.WebApi.Exceptions;
using Amber.WebApi.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Amber.WebApi.Tests.Extensions;

[TestClass]
public class ControllerBaseExtensionsTests
{
    private static ControllerBase CreateController(params Claim[] claims) =>
        new TestController
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
                },
            },
        };

    [TestMethod]
    public void GetSignedInUserId_ValidGuidClaim_ReturnsUserId()
    {
        // Arrange

        var guid = Guid.NewGuid();
        var controller = CreateController(new Claim(ClaimTypes.NameIdentifier, guid.ToString()));

        // Act

        var actual = controller.GetSignedInUserId();

        // Assert

        actual.Value.Should().Be(guid);
    }

    [TestMethod]
    public void GetSignedInUserId_ClaimNotAGuid_ThrowsUnauthorizedException()
    {
        // Arrange

        var controller = CreateController(new Claim(ClaimTypes.NameIdentifier, "not-a-guid"));

        // Act & Assert

        var act = () => controller.GetSignedInUserId();
        act.Should().ThrowExactly<UnauthorizedException>();
    }

    [TestMethod]
    public void GetSignedInUserId_NoClaim_ThrowsUnauthorizedException()
    {
        // Arrange

        var controller = CreateController();

        // Act & Assert

        var act = () => controller.GetSignedInUserId();
        act.Should().ThrowExactly<UnauthorizedException>();
    }

    private sealed class TestController : ControllerBase;
}
