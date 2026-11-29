using Amber.Domain.Users.Entities;
using Amber.Domain.Users.Repositories;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Common;
using Amber.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace Amber.Infrastructure.Users.Repositories;

public class UserSessionRepository(AmberContext amberContext)
    : UnitOfWorkRepositoryBase(amberContext),
        IUserSessionRepository
{
    // A conflict needs a rotation racing each attempt, so a few attempts are plenty.
    private const int MaxSaveAttempts = 5;

    public async Task AddAsync(UserSession session) =>
        await AmberContext.UserSessions.AddAsync(session);

    public Task<UserSession?> GetByIdIfExistsAsync(UserSessionId sessionId) =>
        AmberContext.UserSessions.FirstOrDefaultAsync(s => s.Id == sessionId);

    public async Task<IReadOnlyList<UserSession>> GetAllForUserAsync(UserId userId) =>
        await AmberContext.UserSessions.Where(s => s.UserId == userId).ToListAsync();

    public Task<SessionAuthState?> GetAuthStateIfExistsAsync(UserSessionId sessionId) =>
        (
            from session in AmberContext.UserSessions
            where session.Id == sessionId
            join user in AmberContext.Users on session.UserId equals user.Id
            select new SessionAuthState(user.Username.Value, user.SignOutDate, session.RevokedAt)
        ).FirstOrDefaultAsync();

    public void Remove(UserSession session) => AmberContext.UserSessions.Remove(session);

    public async Task<bool> TrySaveRotationAsync(UserSession session)
    {
        try
        {
            await AmberContext.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Leave the context as if the rotation never happened.
            AmberContext.Entry(session).State = EntityState.Detached;
            return false;
        }
    }

    public async Task SaveChangesReapplyingOnConflictAsync(Action<UserSession> reapply)
    {
        for (var attempt = 0; attempt < MaxSaveAttempts - 1; attempt++)
        {
            try
            {
                await AmberContext.SaveChangesAsync();
                return;
            }
            catch (DbUpdateConcurrencyException ex)
            {
                foreach (var entry in ex.Entries)
                {
                    // Detaches the entry if its row was deleted.
                    await entry.ReloadAsync();
                    if (entry.State != EntityState.Detached && entry.Entity is UserSession session)
                    {
                        reapply(session);
                    }
                }
            }
        }

        // The last attempt lets a conflict reach the caller.
        await AmberContext.SaveChangesAsync();
    }
}
