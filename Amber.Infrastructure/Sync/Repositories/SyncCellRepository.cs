using Amber.Domain.Sync.Entities;
using Amber.Domain.Sync.Repositories;
using Amber.Domain.Sync.ValueObjects;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Common;
using Amber.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace Amber.Infrastructure.Sync.Repositories;

public class SyncCellRepository(AmberContext amberContext)
    : UnitOfWorkRepositoryBase(amberContext),
        ISyncCellRepository
{
    public async Task<PushedServerSeqs?> TryUpsertCellsAsync(
        UserId userId,
        IList<SyncCell> cells,
        long maxStoragePerUserInBytes,
        CancellationToken cancellationToken = default
    )
    {
        await using var transaction = await AmberContext.Database.BeginTransactionAsync(
            cancellationToken
        );
        var state = await LockUserSyncStateAsync(userId, cancellationToken);

        // Keep only the last-writing cell per (table, row, column) within the batch itself,
        // so a batch that touches the same cell more than once doesn't race against itself.
        var dedupedCells = cells
            .GroupBy(c => (c.Id.Table, c.Id.RowId, c.Id.Column))
            .Select(g =>
                g.Aggregate((latest, next) => next.Hlc.IsAfter(latest.Hlc) ? next : latest)
            )
            .ToList();

        var tables = dedupedCells.Select(c => c.Id.Table).Distinct().ToList();
        var rowIds = dedupedCells.Select(c => c.Id.RowId).Distinct().ToList();

        // Every column of the touched rows, not just the pushed ones, so a new tombstone can
        // find the row's older cells. Values are never loaded, only compared by HLC and replaced.
        var storedCells = await AmberContext
            .SyncCells.Where(c =>
                c.UserId == userId && tables.Contains(c.Table) && rowIds.Contains(c.RowId)
            )
            .Select(c => new StoredCell(
                c.Table,
                c.RowId,
                c.Column,
                new Hlc(c.Hlc.Value),
                c.SizeInBytes
            ))
            .ToListAsync(cancellationToken);

        var storedByKey = storedCells.ToDictionary(c => (c.Table, c.RowId, c.Column));
        var tombstones = storedCells
            .Where(c => c.Column == SyncCell.DeletedColumn)
            .ToDictionary(c => (c.Table, c.RowId), c => c.Hlc);
        var writtenTombstones = new Dictionary<(string Table, string RowId), Hlc>();
        var writes = new List<(SyncCell Cell, bool IsNew)>();
        long storageDelta = 0;

        // Tombstones go first so a batch's own older cells for a deleted row are dropped too.
        foreach (
            var cell in dedupedCells.OrderByDescending(c => c.Id.Column == SyncCell.DeletedColumn)
        )
        {
            storedByKey.TryGetValue((cell.Id.Table, cell.Id.RowId, cell.Id.Column), out var stored);
            var rowKey = (cell.Id.Table, cell.Id.RowId);

            if (stored is not null && !cell.Hlc.IsAfter(stored.Hlc))
            {
                continue;
            }

            if (cell.Id.Column == SyncCell.DeletedColumn)
            {
                tombstones[rowKey] = cell.Hlc;
                writtenTombstones[rowKey] = cell.Hlc;
            }
            else if (
                tombstones.TryGetValue(rowKey, out var tombstone) && !cell.Hlc.IsAfter(tombstone)
            )
            {
                // Older than the row's delete: storing it would keep a dead payload around.
                continue;
            }

            var written = new SyncCell(
                new SyncCellId(userId, cell.Id.Table, cell.Id.RowId, cell.Id.Column),
                cell.Value,
                cell.Hlc,
                cell.DeviceId
            );
            writes.Add((written, stored is null));
            storageDelta += written.SizeInBytes - (stored?.SizeInBytes ?? 0);
        }

        if (writes.Count == 0)
        {
            return new PushedServerSeqs(state.LastServerSeq, state.LastServerSeq);
        }

        // A deleted row only needs its tombstone, so its older cells (e.g. a whole PDF) are
        // dropped instead of being stored and re-sent to every pulling device. Newer cells stay,
        // since they resurrect the row; cells overwritten in this batch are newer by definition.
        var writtenKeys = writes
            .Select(w => (w.Cell.Table, w.Cell.RowId, w.Cell.Column))
            .ToHashSet();
        var staleCells = storedCells
            .Where(c =>
                c.Column != SyncCell.DeletedColumn
                && !writtenKeys.Contains((c.Table, c.RowId, c.Column))
                && writtenTombstones.TryGetValue((c.Table, c.RowId), out var tombstone)
                && !c.Hlc.IsAfter(tombstone)
            )
            .ToList();
        storageDelta -= staleCells.Sum(c => c.SizeInBytes);

        // Checked before writing so a rejected push never sends its payloads to the database.
        // A push that doesn't grow storage is always let through, even for a user over the limit.
        if (storageDelta > 0 && state.UsedStorageInBytes + storageDelta > maxStoragePerUserInBytes)
        {
            return null;
        }

        var previousServerSeq = state.LastServerSeq;
        var serverSeq = previousServerSeq;
        var writtenAt = DateTime.UtcNow;
        var trackedEntities = new List<object>();

        foreach (var (cell, isNew) in writes)
        {
            cell.ServerSeq = ++serverSeq;
            cell.WrittenAt = writtenAt;

            // Update() on a fresh instance issues an UPDATE by key without loading the old row.
            if (isNew)
            {
                AmberContext.SyncCells.Add(cell);
            }
            else
            {
                AmberContext.SyncCells.Update(cell);
            }

            trackedEntities.Add(cell);
        }

        foreach (var stale in staleCells)
        {
            var stub = new SyncCell(
                new SyncCellId(userId, stale.Table, stale.RowId, stale.Column),
                null,
                stale.Hlc,
                string.Empty
            );
            AmberContext.SyncCells.Remove(stub);
            trackedEntities.Add(stub);
        }

        // Absolute values are safe because the row is locked. Tracking the row, rather than a
        // separate ExecuteUpdate, sends its UPDATE in the same batch as the cell writes.
        state.ApplyPush(serverSeq, storageDelta, writtenAt);
        AmberContext.UserSyncStates.Update(state);
        trackedEntities.Add(state);

        await AmberContext.SaveChangesAsync(cancellationToken);

        // The cells and the counters commit together, or not at all.
        await transaction.CommitAsync(cancellationToken);

        // Detached so a later push on the same context can attach its own instances for these keys.
        foreach (var entity in trackedEntities)
        {
            AmberContext.Entry(entity).State = EntityState.Detached;
        }

        // Unbroken, as the user's row lock keeps other pushes out until this one commits.
        return new PushedServerSeqs(previousServerSeq, serverSeq);
    }

    /// <summary>
    /// Takes the user's sync-state row lock for the rest of the transaction, creating the row
    /// on the user's first push, and returns its current values.
    /// </summary>
    /// <remarks>
    /// An upsert with a no-op DO UPDATE rather than SELECT ... FOR UPDATE, which SQLite (used by
    /// the tests) doesn't support. Postgres holds the row lock until commit, so a concurrent push
    /// for the same user waits here, then reads the stored cells only after this one has committed.
    /// </remarks>
    private async Task<UserSyncState> LockUserSyncStateAsync(
        UserId userId,
        CancellationToken cancellationToken
    )
    {
        // One round trip: creates the row if missing, locks it via the no-op DO UPDATE, and
        // returns its latest committed values. Not composed further (e.g. SingleAsync), since
        // EF can't wrap an INSERT in a subquery.
        var states = await AmberContext
            .UserSyncStates.FromSql(
                $"""
                INSERT INTO user_sync_states ("UserId", "LastServerSeq", "UsedStorageInBytes")
                VALUES ({userId.Value}, 0, 0)
                ON CONFLICT ("UserId") DO UPDATE
                SET "LastServerSeq" = user_sync_states."LastServerSeq"
                RETURNING "UserId", "LastServerSeq", "UsedStorageInBytes", "LastWrittenAt"
                """
            )
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return states.Single();
    }

    private record StoredCell(string Table, string RowId, string Column, Hlc Hlc, long SizeInBytes);

    public async Task<SyncCellsPage> GetCellsAfterServerSeqAsync(
        UserId userId,
        long sinceServerSeq,
        int pageSize,
        long maxPageSizeInBytes,
        CancellationToken cancellationToken = default
    )
    {
        // A running total picks the page in the database, so values past the limit are never loaded.
        // Raw SQL because LINQ has no window functions. Only the first cell has nothing before it.
        var cells = await AmberContext
            .SyncCells.FromSql(
                $"""
                SELECT * FROM (
                    SELECT *, SUM("SizeInBytes") OVER (ORDER BY "ServerSeq") AS total_size
                    FROM sync_cells
                    WHERE "UserId" = {userId.Value} AND "ServerSeq" > {sinceServerSeq}
                    ORDER BY "ServerSeq"
                    LIMIT {pageSize}
                ) AS page
                WHERE total_size <= {maxPageSizeInBytes} OR total_size = "SizeInBytes"
                """
            )
            .AsNoTracking()
            .OrderBy(c => c.ServerSeq)
            .ToListAsync(cancellationToken);

        if (cells.Count == 0)
        {
            return new SyncCellsPage(cells, HasMore: false);
        }

        var lastServerSeq = cells[^1].ServerSeq;
        var hasMore = await AmberContext.SyncCells.AnyAsync(
            c => c.UserId == userId && c.ServerSeq > lastServerSeq,
            cancellationToken
        );

        return new SyncCellsPage(cells, hasMore);
    }

    public Task<long> CalculateUserUsedStorageInBytesAsync(
        UserId userId,
        CancellationToken cancellationToken = default
    )
    {
        return AmberContext
            .UserSyncStates.Where(s => s.UserId == userId)
            .Select(s => s.UsedStorageInBytes)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<long> CalculateTotalUsedStorageInBytesAsync(
        CancellationToken cancellationToken = default
    )
    {
        return AmberContext.UserSyncStates.SumAsync(s => s.UsedStorageInBytes, cancellationToken);
    }
}
