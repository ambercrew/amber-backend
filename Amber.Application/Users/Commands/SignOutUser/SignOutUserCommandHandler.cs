using Amber.Domain.Users.Repositories;
using Amber.Domain.Users.Services;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Users.Commands.SignOutUser;

/// <summary>Signs the user out on every device.</summary>
public class SignOutUserCommandHandler(
    IUserRepository userRepository,
    IUserSignOutService userSignOutService
) : ICommandHandler<SignOutUserCommand>
{
    public async Task HandleAsync(
        SignOutUserCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var user = await userRepository.GetUserByUsernameAsync(command.Username);
        await userSignOutService.SignOutEverywhereAsync(user);
    }
}
