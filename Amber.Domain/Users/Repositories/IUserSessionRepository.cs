using Amber.Domain.Common.Interfaces;
using Amber.Domain.Users.Entities;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Users.Repositories;

public interface IUserSessionRepository : IUnitOfWorkRepository
{
    Task AddAsync(UserSession session);

    Task<UserSession?> GetByIdIfExistsAsync(UserSessionId sessionId);

    Task<IReadOnlyList<UserSession>> GetAllForUserAsync(UserId userId);

    /// <summary>
    /// Reads, in one primary-key lookup, what every authenticated request checks its access token
    /// against. Null if the session doesn't exist (any more).
    /// </summary>
    Task<SessionAuthState?> GetAuthStateIfExistsAsync(UserSessionId sessionId);

    void Remove(UserSession session);

    /// <summary>
    /// Saves a rotation of <paramref name="session" />. Returns false, saving nothing, if another
    /// request rotated or changed the session since it was loaded.
    /// </summary>
    Task<bool> TrySaveRotationAsync(UserSession session);

    /// <summary>
    /// Saves every change. A session another request changed in the meantime is reloaded, given to
    /// <paramref name="reapply" /> and saved again; one deleted in the meantime is dropped.
    /// </summary>
    Task SaveChangesReapplyingOnConflictAsync(Action<UserSession> reapply);
}
