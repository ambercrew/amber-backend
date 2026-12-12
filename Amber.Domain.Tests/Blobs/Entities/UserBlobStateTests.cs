using Amber.Domain.Blobs.Entities;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Tests.Blobs.Entities;

[TestClass]
public class UserBlobStateTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Window = TimeSpan.FromDays(30);

    [TestMethod]
    public void TryReserve_FitsInLimit_ReservesAndReturnsTrue()
    {
        // Arrange

        var state = new UserBlobState(UserId.New());

        // Act

        var actual = state.TryReserve(100, 100);

        // Assert

        actual.Should().BeTrue();
        state.UsedStorageInBytes.Should().Be(100);
    }

    [TestMethod]
    public void TryReserve_ExceedsLimit_ReturnsFalseAndReservesNothing()
    {
        // Arrange

        var state = new UserBlobState(UserId.New());
        state.TryReserve(60, 100);

        // Act

        var actual = state.TryReserve(41, 100);

        // Assert

        actual.Should().BeFalse();
        state.UsedStorageInBytes.Should().Be(60);
    }

    [TestMethod]
    public void Release_MoreThanUsed_StopsAtZero()
    {
        // Arrange

        var state = new UserBlobState(UserId.New());
        state.TryReserve(10, 100);

        // Act

        state.Release(50);

        // Assert

        state.UsedStorageInBytes.Should().Be(0);
    }

    [TestMethod]
    public void TryRecordDownload_ExceedsLimitInWindow_ReturnsFalseAndCountsNothing()
    {
        // Arrange

        var state = new UserBlobState(UserId.New());
        state.TryRecordDownload(80, 100, Window, Now);

        // Act

        var actual = state.TryRecordDownload(30, 100, Window, Now.AddDays(1));

        // Assert

        actual.Should().BeFalse();
        state.Downloads.Bytes.Should().Be(80);
        state.Downloads.StartedAt.Should().Be(Now);
    }

    [TestMethod]
    public void TryRecordDownload_WindowPassed_StartsNewWindow()
    {
        // Arrange

        var state = new UserBlobState(UserId.New());
        state.TryRecordDownload(80, 100, Window, Now);

        // Act

        var actual = state.TryRecordDownload(30, 100, Window, Now + Window);

        // Assert

        actual.Should().BeTrue();
        state.Downloads.Bytes.Should().Be(30);
        state.Downloads.StartedAt.Should().Be(Now + Window);
    }

    [TestMethod]
    public void TryRecordUpload_ExceedsLimitInWindow_ReturnsFalseAndCountsNothing()
    {
        // Arrange

        var state = new UserBlobState(UserId.New());
        state.TryRecordUpload(80, 100, TimeSpan.FromDays(1), Now);

        // Act

        var actual = state.TryRecordUpload(30, 100, TimeSpan.FromDays(1), Now.AddHours(1));

        // Assert

        actual.Should().BeFalse();
        state.Uploads.Bytes.Should().Be(80);
    }

    [TestMethod]
    public void TryRecordUpload_ReleaseAfterRecording_KeepsCount()
    {
        // Arrange

        var state = new UserBlobState(UserId.New());
        state.TryReserve(80, 1000);
        state.TryRecordUpload(80, 100, TimeSpan.FromDays(1), Now);

        // Act

        state.Release(80);

        // Assert

        state.Uploads.Bytes.Should().Be(80);
    }
}
