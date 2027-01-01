using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Sync.Entities;

/// <summary>
/// Per-user sync bookkeeping, updated in the same transaction as the user's cells. Its row is
/// also what a push locks, so pushes for one user run one at a time across every API instance.
/// </summary>
public class UserSyncState
{
    // Private parameterless constructor for EF Core
    private UserSyncState() { }

    public UserSyncState(UserId userId)
    {
        UserId = userId;
    }

    public UserId UserId { get; init; }

    /// <summary>
    /// The highest <see cref="SyncCell.ServerSeq"/> handed out to this user. Never goes down,
    /// even when that cell is later deleted, so a sequence number is never reused.
    /// </summary>
    public long LastServerSeq { get; private set; }

    /// <summary>
    /// Sum of <see cref="SyncCell.SizeInBytes"/> over the user's cells.
    /// </summary>
    public long UsedStorageInBytes { get; private set; }

    /// <summary>
    /// When a push last wrote a cell, null before the first; the latest
    /// <see cref="SyncCell.WrittenAt"/>. Inactive users are found, and deleted, by it.
    /// </summary>
    public DateTime? LastWrittenAt { get; private set; }

    /// <summary>
    /// Records a push at <paramref name="writtenAt"/> that handed out sequence numbers up to
    /// <paramref name="lastServerSeq"/> and changed the user's stored size by
    /// <paramref name="storageDelta"/> bytes.
    /// </summary>
    public void ApplyPush(long lastServerSeq, long storageDelta, DateTime writtenAt)
    {
        LastWrittenAt = writtenAt;
        LastServerSeq = lastServerSeq;
        UsedStorageInBytes += storageDelta;
    }
}
