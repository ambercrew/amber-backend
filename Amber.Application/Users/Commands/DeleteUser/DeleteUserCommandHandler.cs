using Amber.Application.Blobs.Services;
using Amber.Application.Users.Commands;
using Amber.Application.Users.Services;
using Amber.Domain.Blobs.Repositories;
using Amber.Domain.Users.Repositories;
using LiteBus.Commands.Abstractions;
using Microsoft.Extensions.Logging;

namespace Amber.Application.Users.Commands.DeleteUser;

public class DeleteUserCommandHandler(
    IUserRepository userRepository,
    IUserDeletionEmailSender userDeletionEmailSender,
    IBlobStorageService blobStorageService,
    IUserBlobRepository userBlobRepository,
    ILogger<DeleteUserCommandHandler> logger
) : ICommandHandler<DeleteUserCommand>
{
    public async Task HandleAsync(
        DeleteUserCommand command,
        CancellationToken cancellationToken = default
    )
    {
        logger.LogInformation("Deleting user with id {Id}.", command.UserId);

        var user = await userRepository.GetUserByIdAsync(command.UserId);

        // Forget the user's blobs first, so a deletion that fails past this point can't leave rows
        // saying files are ready whose objects are gone: the app then just uploads them again.
        await userBlobRepository.RunLockedAsync(
            command.UserId,
            async state =>
            {
                await userBlobRepository.RemoveAllForUserAsync(command.UserId, cancellationToken);
                state.Release(state.UsedStorageInBytes);
                return true;
            },
            cancellationToken
        );

        // From here on, a client going away mustn't stop the deletion halfway.
        var uncancellable = CancellationToken.None;

        // The slow part, outside the lock: its transaction must not sit idle past PostgreSQL's
        // idle_in_transaction_session_timeout. The pass under the lock only catches what's new.
        await blobStorageService.DeleteAllForUserAsync(command.UserId, uncancellable);

        // Under the user's blob lock, so no upload can start or be recorded between the wipe and the
        // delete. If the wipe fails the user is kept, and a retry (or the next inactive-user run)
        // deletes the objects left over.
        await userBlobRepository.RunLockedAsync(
            command.UserId,
            async _ =>
            {
                await blobStorageService.DeleteAllForUserAsync(command.UserId, uncancellable);

                var count = await userRepository.DeleteUserByIdAsync(command.UserId);
                if (count == 0)
                {
                    throw new UserNotFoundException("User does not exist.");
                }

                return true;
            },
            uncancellable
        );

        try
        {
            await userDeletionEmailSender.SendDeletionEmailAsync(user);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Failed to send deletion email to user with id {Id}.",
                command.UserId
            );
        }
    }
}
