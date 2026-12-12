using Amber.Application.Blobs.Services;
using Amber.Application.Users.Commands.DeleteUser;
using Amber.Application.Users.Services;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Blobs.Repositories;
using Amber.Infrastructure.Users.Repositories;
using Amber.TestUtils;
using Amber.TestUtils.Blobs;
using Amber.TestUtils.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Amber.Application.Tests.Users.Commands.DeleteUser;

[TestClass]
public class DeleteUserCommandHandlerTests : RepositoryTestBase
{
    private DeleteUserCommandHandler _handler = null!;
    private IUserDeletionEmailSender _deletionEmailSender = null!;
    private IBlobStorageService _blobStorageService = null!;
    private UserRepository _userRepository = null!;
    private UserBlobRepository _userBlobRepository = null!;

    [TestInitialize]
    public void Initialize()
    {
        _userRepository = new UserRepository(AmberContext);
        _deletionEmailSender = Substitute.For<IUserDeletionEmailSender>();
        _blobStorageService = Substitute.For<IBlobStorageService>();
        _userBlobRepository = new UserBlobRepository(AmberContext);
        _handler = new DeleteUserCommandHandler(
            _userRepository,
            _deletionEmailSender,
            _blobStorageService,
            _userBlobRepository,
            Substitute.For<ILogger<DeleteUserCommandHandler>>()
        );
    }

    [TestMethod]
    public async Task HandleAsync_UserDoesNotExist_ThrowsInvalidOperationException()
    {
        // Arrange

        var command = new DeleteUserCommand(UserId.New());

        // Act & Assert

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () =>
            await _handler.HandleAsync(command)
        );
    }

    [TestMethod]
    public async Task HandleAsync_ValidInput_DeletesUser()
    {
        // Arrange

        var user = UserTestUtils.CreateUser("test-user");
        await _userRepository.AddAsync(user);
        await _userRepository.SaveChangesAsync();

        var command = new DeleteUserCommand(user.Id);

        // Act

        await _handler.HandleAsync(command);

        // Assert

        var deletedUser = await _userRepository.GetUserByUsernameIfExistsAsync(user.Username);
        deletedUser.Should().BeNull();

        await _deletionEmailSender.Received().SendDeletionEmailAsync(user);
    }

    [TestMethod]
    public async Task HandleAsync_ValidInput_DeletesUsersStoredObjectsBeforeAndUnderLock()
    {
        // Arrange

        var user = UserTestUtils.CreateUser("test-user");
        await _userRepository.AddAsync(user);
        await _userRepository.SaveChangesAsync();

        var command = new DeleteUserCommand(user.Id);

        // Act

        await _handler.HandleAsync(command);

        // Assert

        // Once outside the lock for the slow part, then under it for anything started meanwhile.
        await _blobStorageService
            .Received(2)
            .DeleteAllForUserAsync(user.Id, Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task HandleAsync_DeletingStoredObjectsFails_KeepsUser()
    {
        // Arrange

        var user = UserTestUtils.CreateUser("test-user");
        await _userRepository.AddAsync(user);
        await _userRepository.SaveChangesAsync();

        _blobStorageService
            .DeleteAllForUserAsync(Arg.Any<UserId>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new HttpRequestException("Storage is down.")));

        var command = new DeleteUserCommand(user.Id);

        // Act & Assert

        await Assert.ThrowsExactlyAsync<HttpRequestException>(async () =>
            await _handler.HandleAsync(command)
        );
        var kept = await _userRepository.GetUserByUsernameIfExistsAsync(user.Username);
        kept.Should().NotBeNull();
    }

    [TestMethod]
    public async Task HandleAsync_DeletingStoredObjectsFails_KeepsUserWithoutBlobRows()
    {
        // Arrange

        var user = UserTestUtils.CreateUser("test-user");
        await _userRepository.AddAsync(user);
        await _userRepository.SaveChangesAsync();
        AmberContext.UserBlobs.Add(BlobTestUtils.CreateReadyBlob(user.Id, sizeInBytes: 42));
        await AmberContext.SaveChangesAsync();
        await _userBlobRepository.RunLockedAsync(user.Id, state =>
            Task.FromResult(state.TryReserve(42, long.MaxValue))
        );

        _blobStorageService
            .DeleteAllForUserAsync(Arg.Any<UserId>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new HttpRequestException("Storage is down.")));

        var command = new DeleteUserCommand(user.Id);

        // Act & Assert

        await Assert.ThrowsExactlyAsync<HttpRequestException>(async () =>
            await _handler.HandleAsync(command)
        );
        // No row may claim a file is ready when its object may be gone: the app uploads it again.
        (await AmberContext.UserBlobs.AsNoTracking().CountAsync()).Should().Be(0);
        (await _userBlobRepository.GetUsedStorageInBytesAsync(user.Id)).Should().Be(0);
    }

    [TestMethod]
    public async Task HandleAsync_RequestCancelled_StillWipesStorageUncancellable()
    {
        // Arrange

        var user = UserTestUtils.CreateUser("test-user");
        await _userRepository.AddAsync(user);
        await _userRepository.SaveChangesAsync();

        var command = new DeleteUserCommand(user.Id);
        using var cancellation = new CancellationTokenSource();

        // Act

        await _handler.HandleAsync(command, cancellation.Token);

        // Assert

        await _blobStorageService
            .Received(2)
            .DeleteAllForUserAsync(user.Id, CancellationToken.None);
    }
}
