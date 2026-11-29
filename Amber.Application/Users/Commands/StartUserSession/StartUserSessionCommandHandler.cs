using Amber.Application.Users.Dto;
using Amber.Domain.Users.Configurations;
using Amber.Domain.Users.Entities;
using Amber.Domain.Users.Repositories;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Users.Commands.StartUserSession;

public class StartUserSessionCommandHandler(
    IUserSessionRepository userSessionRepository,
    UserSessionConfiguration userSessionConfiguration
) : ICommandHandler<StartUserSessionCommand, UserSessionDto>
{
    public async Task<UserSessionDto> HandleAsync(
        StartUserSessionCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var now = DateTime.UtcNow;

        // Pruning on sign-in bounds each user's rows without a cleanup job.
        foreach (var session in await userSessionRepository.GetAllForUserAsync(command.UserId))
        {
            RemoveIfStale(session, now);
        }

        var (newSession, token) = UserSession.Start(
            command.UserId,
            now,
            userSessionConfiguration.RefreshTokenLifetime
        );
        await userSessionRepository.AddAsync(newSession);
        await userSessionRepository.SaveChangesReapplyingOnConflictAsync(s =>
            RemoveIfStale(s, now)
        );

        return new UserSessionDto(newSession.Id, token.ToString());
    }

    private void RemoveIfStale(UserSession session, DateTime now)
    {
        if (!session.IsActive(now))
        {
            userSessionRepository.Remove(session);
        }
    }
}
