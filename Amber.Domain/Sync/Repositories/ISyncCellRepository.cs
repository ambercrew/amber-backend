using Amber.Domain.Common.Interfaces;
using Amber.Domain.Sync.Entities;
using Amber.Domain.Sync.ValueObjects;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Sync.Repositories;

public interface ISyncCellRepository : IUnitOfWorkRepository
{
    /// <summary>
    /// Applies the given cells for the user using last-write-wins conflict resolution:
    /// a cell is only written (inserted or updated) if it has no existing counterpart, or
    /// its HLC is after the existing cell's HLC. Winning cells are assigned a new
    /// <see cref="SyncCell.ServerSeq"/>. If the batch grows the user's used storage above
    /// <paramref name="maxStoragePerUserInBytes"/>, nothing is persisted; a batch that doesn't
    /// grow it is always applied. Concurrent calls for the same user, from any API instance,
    /// run one at a time.
    /// </summary>
    /// <returns>The server seqs the batch wrote; null if it was rejected for exceeding the storage limit.</returns>
    Task<PushedServerSeqs?> TryUpsertCellsAsync(
        UserId userId,
        IList<SyncCell> cells,
        long maxStoragePerUserInBytes,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Returns the user's next cells after <paramref name="sinceServerSeq"/>, in order: at most
    /// <paramref name="pageSize"/> of them and <paramref name="maxPageSizeInBytes"/> in total, but
    /// always at least one if any are left, so a cell above the limit can't block the pull.
    /// </summary>
    Task<SyncCellsPage> GetCellsAfterServerSeqAsync(
        UserId userId,
        long sinceServerSeq,
        int pageSize,
        long maxPageSizeInBytes,
        CancellationToken cancellationToken = default
    );

    Task<long> CalculateUserUsedStorageInBytesAsync(
        UserId userId,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Total size of every user's stored cells, for the storage metric.
    /// </summary>
    Task<long> CalculateTotalUsedStorageInBytesAsync(CancellationToken cancellationToken = default);
}
