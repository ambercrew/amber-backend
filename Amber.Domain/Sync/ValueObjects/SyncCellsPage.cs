using Amber.Domain.Sync.Entities;

namespace Amber.Domain.Sync.ValueObjects;

/// <summary>
/// One page of a user's cells, ordered by server seq. <paramref name="HasMore" /> says whether cells
/// come after it: a page can end at its size limit, so its count doesn't tell.
/// </summary>
public record SyncCellsPage(IList<SyncCell> Cells, bool HasMore);
