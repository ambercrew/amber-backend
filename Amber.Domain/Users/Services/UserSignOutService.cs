using Amber.Domain.Users.Entities;
using Amber.Domain.Users.Repositories;

namespace Amber.Domain.Users.Services;

public class UserSignOutService(IUserSessionRepository userSessionRepository) : IUserSignOutService
{
    /// <summary>
    /// Moves the user's sign-out date and revokes their sessions in one save, along with any other
    /// pending change to the user (e.g. a new password), so none of it commits without the rest.
    /// </summary>
    public async Task SignOutEverywhereAsync(User user)
    {
        var sessions = await userSessionRepository.GetAllForUserAsync(user.Id);

        // Read after loading the sessions: a refresh that rotated one before then stamped its
        // access token earlier still, so the sign-out date ends that token too.
        var now = DateTime.UtcNow;
        user.SignOutDate = now;
        foreach (var session in sessions)
        {
            session.Revoke(now);
        }

        await userSessionRepository.SaveChangesReapplyingOnConflictAsync(session =>
        {
            // A refresh rotated this session after it was loaded. Revoking it again is what ends
            // the token that refresh issued, since JwtAuthEvents rejects a revoked session's tokens;
            // the newer sign-out date is only a backstop, as API instances' clocks can drift.
            now = DateTime.UtcNow;
            user.SignOutDate = now;
            session.Revoke(now);
        });
    }
}
