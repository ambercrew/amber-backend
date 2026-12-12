using Amber.Application.Users.Commands;
using Amber.Domain.Users.Entities;
using Amber.Infrastructure.Blobs.Repositories;
using Amber.TestUtils;
using Amber.TestUtils.Blobs;
using Amber.TestUtils.Users;
using Microsoft.EntityFrameworkCore;

namespace Amber.Infrastructure.Tests.Blobs.Repositories;

[TestClass]
public class UserBlobRepositoryTests : RepositoryTestBase
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    private UserBlobRepository _repository = null!;
    private User _user = null!;

    [TestInitialize]
    public async Task InitializeAsync()
    {
        _repository = new UserBlobRepository(AmberContext);
        _user = UserTestUtils.CreateUser("blob-user");
        AmberContext.Users.Add(_user);
        await AmberContext.SaveChangesAsync();
        AmberContext.ChangeTracker.Clear();
    }

    private async Task AddBlobsAsync(params Domain.Blobs.Entities.UserBlob[] blobs)
    {
        AmberContext.UserBlobs.AddRange(blobs);
        await AmberContext.SaveChangesAsync();
        AmberContext.ChangeTracker.Clear();
    }

    [TestMethod]
    public async Task RunLockedAsync_FirstCall_CreatesEmptyState()
    {
        // Act

        var actual = await _repository.RunLockedAsync(_user.Id, state => Task.FromResult(state));

        // Assert

        actual.UserId.Should().Be(_user.Id);
        actual.UsedStorageInBytes.Should().Be(0);
        (await AmberContext.UserBlobStates.CountAsync()).Should().Be(1);
    }

    [TestMethod]
    public async Task RunLockedAsync_UserDeleted_ThrowsUserNotFoundExceptionAndCreatesNoState()
    {
        // Arrange

        await AmberContext.Users.Where(u => u.Id == _user.Id).ExecuteDeleteAsync();

        // Act & Assert

        await Assert.ThrowsExactlyAsync<UserNotFoundException>(() =>
            _repository.RunLockedAsync(_user.Id, _ => Task.FromResult(true))
        );
        (await AmberContext.UserBlobStates.CountAsync()).Should().Be(0);
    }

    [TestMethod]
    public async Task RunLockedAsync_ActionChangesStateAndAddsBlob_SavesBoth()
    {
        // Arrange

        var blob = BlobTestUtils.CreatePendingBlob(_user.Id, sizeInBytes: 42);

        // Act

        await _repository.RunLockedAsync(_user.Id, async state =>
        {
            state.TryReserve(42, 100);
            await _repository.AddAsync(blob);
            return true;
        });

        // Assert

        (await _repository.GetUsedStorageInBytesAsync(_user.Id)).Should().Be(42);
        (await _repository.GetByHashIfExistsAsync(_user.Id, blob.Hash)).Should().NotBeNull();
    }

    [TestMethod]
    public async Task RunLockedAsync_ActionThrows_SavesNothing()
    {
        // Arrange

        var blob = BlobTestUtils.CreatePendingBlob(_user.Id, sizeInBytes: 42);

        // Act

        var act = () => _repository.RunLockedAsync<bool>(_user.Id, async state =>
            {
                state.TryReserve(42, 100);
                await _repository.AddAsync(blob);
                throw new InvalidOperationException("Refused.");
            });

        // Assert

        await act.Should().ThrowExactlyAsync<InvalidOperationException>();
        (await _repository.GetUsedStorageInBytesAsync(_user.Id)).Should().Be(0);
        (await _repository.GetByHashIfExistsAsync(_user.Id, blob.Hash)).Should().BeNull();
    }

    [TestMethod]
    public async Task RunLockedAsync_AfterCallThatThrew_RunsWithoutItsChanges()
    {
        // Arrange

        var blob = BlobTestUtils.CreatePendingBlob(_user.Id, sizeInBytes: 42);
        var failing = () => _repository.RunLockedAsync<bool>(_user.Id, async state =>
            {
                state.TryReserve(42, 100);
                await _repository.AddAsync(blob);
                throw new InvalidOperationException("Refused.");
            });
        await failing.Should().ThrowExactlyAsync<InvalidOperationException>();

        // Act

        await _repository.RunLockedAsync(_user.Id, state =>
            Task.FromResult(state.TryReserve(5, 100))
        );

        // Assert

        (await _repository.GetUsedStorageInBytesAsync(_user.Id)).Should().Be(5);
        (await _repository.GetByHashIfExistsAsync(_user.Id, blob.Hash)).Should().BeNull();
    }

    [TestMethod]
    public async Task RunLockedAsync_BlobChangedSinceReadBeforeLock_ReadsItFresh()
    {
        // Arrange

        await AddBlobsAsync(BlobTestUtils.CreatePendingBlob(_user.Id));
        await _repository.GetByHashIfExistsAsync(_user.Id, BlobTestUtils.Hash());
        // Another request completes it, which this context's change tracker doesn't see.
        await AmberContext.UserBlobs.ExecuteUpdateAsync(setters =>
            setters.SetProperty(b => b.CompletedAt, Now).SetProperty(b => b.UploadId, (string?)null)
        );

        // Act

        var actual = await _repository.RunLockedAsync(_user.Id, _ =>
            _repository.GetByHashIfExistsAsync(_user.Id, BlobTestUtils.Hash())
        );

        // Assert

        actual!.IsPending.Should().BeFalse();
        actual.UploadId.Should().BeNull();
    }

    [TestMethod]
    public async Task RunLockedAsync_OtherEntityLoadedBefore_StaysTracked()
    {
        // Arrange

        var user = await AmberContext.Users.SingleAsync(u => u.Id == _user.Id);

        // Act

        await _repository.RunLockedAsync(_user.Id, _ => Task.FromResult(true));

        // Assert

        user.FirstName = "Changed";
        await AmberContext.SaveChangesAsync();
        var saved = await AmberContext.Users.AsNoTracking().SingleAsync(u => u.Id == _user.Id);
        saved.FirstName.Should().Be("Changed");
    }

    [TestMethod]
    public async Task RunLockedAsync_BlobChangedBefore_ThrowsInvalidOperationException()
    {
        // Arrange

        await AddBlobsAsync(BlobTestUtils.CreatePendingBlob(_user.Id));
        var blob = await _repository.GetByHashIfExistsAsync(_user.Id, BlobTestUtils.Hash());
        blob!.Complete(Now);

        // Act & Assert

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            _repository.RunLockedAsync(_user.Id, _ => Task.FromResult(true))
        );
    }

    [TestMethod]
    public async Task RunLockedAsync_CalledTwice_KeepsStateBetweenCalls()
    {
        // Arrange

        await _repository.RunLockedAsync(_user.Id, state =>
            Task.FromResult(state.TryReserve(10, 100))
        );

        // Act

        await _repository.RunLockedAsync(_user.Id, state =>
            Task.FromResult(state.TryReserve(5, 100))
        );

        // Assert

        (await _repository.GetUsedStorageInBytesAsync(_user.Id)).Should().Be(15);
    }

    [TestMethod]
    public async Task GetByHashIfExistsAsync_OnlyOtherUserHasHash_ReturnsNull()
    {
        // Arrange

        var otherUser = UserTestUtils.CreateUser("other-user");
        AmberContext.Users.Add(otherUser);
        await AddBlobsAsync(BlobTestUtils.CreateReadyBlob(otherUser.Id));

        // Act

        var actual = await _repository.GetByHashIfExistsAsync(_user.Id, BlobTestUtils.Hash());

        // Assert

        actual.Should().BeNull();
    }

    [TestMethod]
    public async Task RemoveAllForUserAsync_UserAndOtherUserHaveBlobs_RemovesOnlyTheUsers()
    {
        // Arrange

        var otherUser = UserTestUtils.CreateUser("other-user");
        AmberContext.Users.Add(otherUser);
        await AddBlobsAsync(
            BlobTestUtils.CreateReadyBlob(_user.Id),
            BlobTestUtils.CreatePendingBlob(_user.Id, BlobTestUtils.Hash('b')),
            BlobTestUtils.CreateReadyBlob(otherUser.Id)
        );

        // Act

        await _repository.RunLockedAsync(_user.Id, async _ =>
        {
            await _repository.RemoveAllForUserAsync(_user.Id);
            return true;
        });

        // Assert

        var remaining = await AmberContext.UserBlobs.AsNoTracking().ToListAsync();
        remaining.Should().ContainSingle().Which.UserId.Should().Be(otherUser.Id);
    }

    [TestMethod]
    public async Task RemoveAllForUserAsync_OutsideLock_ThrowsInvalidOperationException()
    {
        // Act & Assert

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            _repository.RemoveAllForUserAsync(_user.Id)
        );
    }

    [TestMethod]
    public async Task Add_SameHashTwiceForUser_ThrowsDbUpdateException()
    {
        // Arrange

        await AddBlobsAsync(BlobTestUtils.CreateReadyBlob(_user.Id));

        // Act

        var act = () => AddBlobsAsync(BlobTestUtils.CreatePendingBlob(_user.Id));

        // Assert

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [TestMethod]
    public async Task GetPendingUploadsIssuedBeforeAsync_MixedBlobs_ReturnsPendingIssuedBeforeCutoffOnly()
    {
        // Arrange

        var old = BlobTestUtils.CreatePendingBlob(
            _user.Id,
            BlobTestUtils.Hash('a'),
            startedAt: Now.AddDays(-2)
        );
        var resumed = BlobTestUtils.CreatePendingBlob(
            _user.Id,
            BlobTestUtils.Hash('d'),
            startedAt: Now.AddDays(-2)
        );
        resumed.Resume(Now);
        await AddBlobsAsync(
            old,
            resumed,
            BlobTestUtils.CreatePendingBlob(_user.Id, BlobTestUtils.Hash('b'), startedAt: Now),
            BlobTestUtils.CreateReadyBlob(
                _user.Id,
                BlobTestUtils.Hash('c'),
                startedAt: Now.AddDays(-2)
            )
        );

        // Act

        var actual = await _repository.GetPendingUploadsIssuedBeforeAsync(Now.AddDays(-1), 10);

        // Assert

        actual.Select(b => b.Id).Should().Equal(old.Id);
    }
}
