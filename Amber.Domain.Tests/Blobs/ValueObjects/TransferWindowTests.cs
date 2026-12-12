using Amber.Domain.Blobs.ValueObjects;

namespace Amber.Domain.Tests.Blobs.ValueObjects;

[TestClass]
public class TransferWindowTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Window = TimeSpan.FromDays(1);

    [TestMethod]
    public void TryRecord_FirstBytes_StartsWindowAndCountsThem()
    {
        // Act

        var actual = TransferWindow.Empty.TryRecord(30, 100, Window, Now, out var recorded);

        // Assert

        actual.Should().BeTrue();
        recorded.Should().Be(new TransferWindow(Now, 30));
    }

    [TestMethod]
    public void TryRecord_FitsInWindow_AddsToCount()
    {
        // Arrange

        var window = new TransferWindow(Now, 30);

        // Act

        var actual = window.TryRecord(70, 100, Window, Now.AddHours(1), out var recorded);

        // Assert

        actual.Should().BeTrue();
        recorded.Should().Be(new TransferWindow(Now, 100));
    }

    [TestMethod]
    public void TryRecord_ExceedsLimit_ReturnsFalseAndLeavesItUnchanged()
    {
        // Arrange

        var window = new TransferWindow(Now, 80);

        // Act

        var actual = window.TryRecord(30, 100, Window, Now.AddHours(1), out var recorded);

        // Assert

        actual.Should().BeFalse();
        recorded.Should().BeNull();
        window.Should().Be(new TransferWindow(Now, 80));
    }

    [TestMethod]
    public void TryRecord_WindowPassed_StartsNewWindow()
    {
        // Arrange

        var window = new TransferWindow(Now, 80);

        // Act

        var actual = window.TryRecord(30, 100, Window, Now + Window, out var recorded);

        // Assert

        actual.Should().BeTrue();
        recorded.Should().Be(new TransferWindow(Now + Window, 30));
    }
}
