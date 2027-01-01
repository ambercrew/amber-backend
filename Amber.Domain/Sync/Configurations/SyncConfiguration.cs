namespace Amber.Domain.Sync.Configurations;

public class SyncConfiguration
{
    /// <summary>The most cells in one pull page.</summary>
    public int SyncCellsPageSize { get; init; }

    /// <summary>
    /// The most bytes of cells in one pull page, as a cell can hold a whole file. A larger cell
    /// still gets a page of its own.
    /// </summary>
    public long MaxSyncCellsPageSizeInBytes { get; init; }

    public long MaxStoragePerUserInBytes { get; init; }
}
