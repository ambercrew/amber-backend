using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Tests.Users.ValueObjects;

[TestClass]
public class RefreshTokenTests
{
    [TestMethod]
    public void TryParse_GeneratedTokenString_ReturnsEqualToken()
    {
        // Arrange

        var token = RefreshToken.Generate(UserSessionId.New());

        // Act

        var parsed = RefreshToken.TryParse(token.ToString(), out var actual);

        // Assert

        parsed.Should().BeTrue();
        actual.Should().Be(token);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("no-separator")]
    [DataRow("not-a-guid.secret")]
    [DataRow("0f8fad5bd9cb469fa16570867728950e.")]
    public void TryParse_MalformedValue_ReturnsFalse(string? value)
    {
        // Arrange

        // The malformed value comes from the data rows.

        // Act

        var parsed = RefreshToken.TryParse(value, out var actual);

        // Assert

        parsed.Should().BeFalse();
        actual.Should().BeNull();
    }
}
