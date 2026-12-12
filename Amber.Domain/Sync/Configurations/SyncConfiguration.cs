namespace Amber.Domain.Sync.Configurations;

public class SyncConfiguration
{
    /// <summary>The most cells in one pull page.</summary>
    public int SyncCellsPageSize { get; init; }

    /// <summary>The most a user's cells can take up in the database, shown to them as "Notes &amp; cards".</summary>
    public long MaxSyncCellsStoragePerUserInBytes { get; init; }
}
