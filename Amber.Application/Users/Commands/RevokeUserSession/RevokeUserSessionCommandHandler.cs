using Amber.Domain.Users.Repositories;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Users.Commands.RevokeUserSession;

public class RevokeUserSessionCommandHandler(IUserSessionRepository userSessionRepository)
    : ICommandHandler<RevokeUserSessionCommand>
{
    public async Task HandleAsync(
        RevokeUserSessionCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var session = await userSessionRepository.GetByIdIfExistsAsync(command.SessionId);
        if (session is null || session.UserId != command.UserId)
        {
            return;
        }

        var now = DateTime.UtcNow;
        session.Revoke(now);
        await userSessionRepository.SaveChangesReapplyingOnConflictAsync(s => s.Revoke(now));
    }
}
