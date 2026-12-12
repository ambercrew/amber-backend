using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Common.Interfaces;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Blobs.Repositories;

public interface IUserBlobRepository : IRepository
{
    /// <summary>
    /// Runs <paramref name="action"/> in a transaction holding the user's <see cref="UserBlobState"/>
    /// row lock, so one user's blob changes run one at a time across every API instance. Changes made
    /// to the state and to tracked blobs are saved and committed together when it returns; if it
    /// throws, nothing is. Blobs can only be changed in here: ones read before are read again under the
    /// lock, and none stay tracked afterwards. Other entities stay tracked, and their pending changes
    /// are saved along with the blobs'. Throws if the user no longer exists, e.g. deleted while
    /// this waited for the lock. Call object storage before or after, not in
    /// <paramref name="action"/>: the transaction holds a database connection while it waits
    /// (only account deletion does, to wipe the files before the user goes).
    /// </summary>
    Task<T> RunLockedAsync<T>(
        UserId userId,
        Func<UserBlobState, Task<T>> action,
        CancellationToken cancellationToken = default
    );

    Task<UserBlob?> GetByHashIfExistsAsync(
        UserId userId,
        BlobHash hash,
        CancellationToken cancellationToken = default
    );

    Task<long> GetUsedStorageInBytesAsync(
        UserId userId,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Pending uploads whose URLs were last issued before <paramref name="cutoff"/>. Untracked, for
    /// the cleanup job to re-read under the user's lock.
    /// </summary>
    Task<IList<UserBlob>> GetPendingUploadsIssuedBeforeAsync(
        DateTime cutoff,
        int limit,
        CancellationToken cancellationToken = default
    );

    Task AddAsync(UserBlob blob);

    void Remove(UserBlob blob);

    /// <summary>Deletes every blob row of the user at once. Only inside <see cref="RunLockedAsync"/>.</summary>
    Task RemoveAllForUserAsync(UserId userId, CancellationToken cancellationToken = default);
}
