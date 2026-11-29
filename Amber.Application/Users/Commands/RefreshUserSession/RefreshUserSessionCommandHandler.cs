using Amber.Application.Users.Dto;
using Amber.Domain.Users.Configurations;
using Amber.Domain.Users.Repositories;
using Amber.Domain.Users.ValueObjects;
using LiteBus.Commands.Abstractions;
using Microsoft.Extensions.Logging;

namespace Amber.Application.Users.Commands.RefreshUserSession;

public class RefreshUserSessionCommandHandler(
    IUserSessionRepository userSessionRepository,
    IUserRepository userRepository,
    UserSessionConfiguration userSessionConfiguration,
    ILogger<RefreshUserSessionCommandHandler> logger
) : ICommandHandler<RefreshUserSessionCommand, RefreshedUserSessionDto>
{
    public async Task<RefreshedUserSessionDto> HandleAsync(
        RefreshUserSessionCommand command,
        CancellationToken cancellationToken = default
    )
    {
        if (!RefreshToken.TryParse(command.RefreshToken, out var presented))
        {
            throw new InvalidRefreshTokenException();
        }

        var session = await userSessionRepository.GetByIdIfExistsAsync(presented.SessionId)
            ?? throw new InvalidRefreshTokenException();
        var user = await userRepository.GetUserByIdAsync(session.UserId);
        var now = DateTime.UtcNow;

        // Signing out everywhere or changing the password moves the sign-out date, which ends
        // every session started before it even if revoking them failed.
        if (session.CreatedAt < user.SignOutDate)
        {
            session.Revoke(now);
            await userSessionRepository.SaveChangesReapplyingOnConflictAsync(s => s.Revoke(now));
            throw new InvalidRefreshTokenException();
        }

        var wasActive = session.IsActive(now);
        if (
            !session.TryRotate(
                presented,
                now,
                userSessionConfiguration.RefreshTokenLifetime,
                out var newToken
            )
        )
        {
            if (wasActive && session.RevokedAt is not null)
            {
                // Reapplied on a conflict, so the revoke sticks even if the token's real holder
                // rotated the session at the same time.
                await userSessionRepository.SaveChangesReapplyingOnConflictAsync(s =>
                    s.Revoke(now)
                );
                logger.LogWarning(
                    "Refresh token reuse for session {SessionId} of user {UserId}, revoked the session.",
                    session.Id,
                    session.UserId
                );
            }

            throw new InvalidRefreshTokenException();
        }

        if (!await userSessionRepository.TrySaveRotationAsync(session))
        {
            throw new ConcurrentRefreshException();
        }

        return new RefreshedUserSessionDto(
            UserInformationDto.FromUser(user),
            new UserSessionDto(session.Id, newToken.ToString()),
            now
        );
    }
}
