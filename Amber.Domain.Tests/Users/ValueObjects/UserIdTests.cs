using System.Text.Json;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Tests.Users.ValueObjects;

[TestClass]
public class UserIdTests
{
    private record Holder(UserId Id);

    [TestMethod]
    public void Equals_SameValue_ReturnsTrue()
    {
        // Arrange

        var value = Guid.NewGuid();

        // Act

        var actual = new UserId(value) == new UserId(value);

        // Assert

        actual.Should().BeTrue();
    }

    [TestMethod]
    public void ToString_GuidId_ReturnsBareGuid()
    {
        // Arrange

        var value = Guid.NewGuid();

        // Act

        var actual = new UserId(value).ToString();

        // Assert

        actual.Should().Be(value.ToString());
    }

    [TestMethod]
    public void Serialize_GuidId_WritesBareGuidString()
    {
        // Arrange

        var value = Guid.NewGuid();

        // Act

        var actual = JsonSerializer.Serialize(new Holder(new(value)));

        // Assert

        actual.Should().Be($$"""{"Id":"{{value}}"}""");
    }

    [TestMethod]
    public void Deserialize_BareGuidString_ReturnsId()
    {
        // Arrange

        var value = Guid.NewGuid();

        // Act

        var actual = JsonSerializer.Deserialize<Holder>($$"""{"Id":"{{value}}"}""");

        // Assert

        actual!.Id.Should().Be(new UserId(value));
    }
}
