using Amber.Domain.Sync.Entities;
using Amber.Domain.Sync.ValueObjects;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Sync.Repositories;
using Amber.TestUtils;
using Amber.TestUtils.Users;
using Microsoft.EntityFrameworkCore;

namespace Amber.Infrastructure.Tests.Sync.Repositories;

[TestClass]
public class SyncCellRepositoryTests : RepositoryTestBase
{
    private SyncCellRepository _syncCellRepository = null!;
    private UserId _userId;

    [TestInitialize]
    public async Task Initialize()
    {
        _syncCellRepository = new(AmberContext);

        var user = UserTestUtils.CreateUser("test-user");
        await AmberContext.Users.AddAsync(user);
        await AmberContext.SaveChangesAsync();
        _userId = user.Id;
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_NewCell_InsertsCellAndAssignsServerSeq()
    {
        // Arrange

        var cell = CreateCell("row-1", "000000000000001-00000001-device1", "value-1");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [cell],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        applied.Should().NotBeNull();
        var stored = AmberContext.SyncCells.Single();
        stored.Id.RowId.Should().Be("row-1");
        stored.ServerSeq.Should().Be(1);
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_AfterEarlierPush_ReturnsServerSeqsItWrote()
    {
        // Arrange

        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [CreateCell("row-1", "000000000000001-00000001-device1", "value-1")],
            maxStoragePerUserInBytes: long.MaxValue
        );
        var cells = new[]
        {
            CreateCell("row-2", "000000000000002-00000001-device1", "value-2"),
            CreateCell("row-3", "000000000000003-00000001-device1", "value-3"),
        };

        // Act

        var actual = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            cells,
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        actual.Should().Be(new PushedServerSeqs(1, 3));
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_OnlyStaleCells_ReturnsEmptyRange()
    {
        // Arrange

        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [CreateCell("row-1", "000000000000002-00000001-device1", "value-1")],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Act

        var actual = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [CreateCell("row-1", "000000000000001-00000001-device1", "older")],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        actual.Should().Be(new PushedServerSeqs(1, 1));
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_IncomingHlcAfterExisting_OverwritesCellAndAdvancesServerSeq()
    {
        // Arrange

        var older = CreateCell("row-1", "000000000000001-00000001-device1", "old");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [older],
            maxStoragePerUserInBytes: long.MaxValue
        );

        var newer = CreateCell("row-1", "000000000000002-00000001-device1", "new");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [newer],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        applied.Should().NotBeNull();
        var stored = AmberContext.SyncCells.Single();
        stored.Value.Should().BeEquivalentTo("new"u8.ToArray());
        stored.ServerSeq.Should().Be(2);
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_IncomingHlcBeforeExisting_DiscardsWriteAndKeepsServerSeq()
    {
        // Arrange

        var newer = CreateCell("row-1", "000000000000002-00000001-device1", "new");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [newer],
            maxStoragePerUserInBytes: long.MaxValue
        );

        var older = CreateCell("row-1", "000000000000001-00000001-device1", "old");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [older],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        applied.Should().NotBeNull();
        var stored = AmberContext.SyncCells.Single();
        stored.Value.Should().BeEquivalentTo("new"u8.ToArray());
        stored.ServerSeq.Should().Be(1);
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_ExceedsMaxStorage_WritesNothingAndReturnsNull()
    {
        // Arrange

        var cell = CreateCell("row-1", "000000000000001-00000001-device1", "value-1");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [cell],
            maxStoragePerUserInBytes: cell.SizeInBytes - 1
        );

        // Assert

        applied.Should().BeNull();
        AmberContext.SyncCells.Should().BeEmpty();
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_OverMaxStorageButBatchFreesSpace_AppliesBatch()
    {
        // Arrange

        var body = CreateCell("row-1", "000000000000001-00000001-device1", "a large body");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [body],
            maxStoragePerUserInBytes: long.MaxValue
        );

        var tombstone = CreateTombstone("row-1", "000000000000002-00000001-device1");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [tombstone],
            maxStoragePerUserInBytes: 0
        );

        // Assert

        applied.Should().NotBeNull();
        var stored = AmberContext.SyncCells.Single();
        stored.Id.Column.Should().Be(SyncCell.DeletedColumn);
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_OverwriteGrowsPastMaxStorage_KeepsOldCellAndReturnsNull()
    {
        // Arrange

        var older = CreateCell("row-1", "000000000000001-00000001-device1", "old");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [older],
            maxStoragePerUserInBytes: long.MaxValue
        );

        var newer = CreateCell("row-1", "000000000000002-00000001-device1", "a much longer value");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [newer],
            maxStoragePerUserInBytes: newer.SizeInBytes - 1
        );

        // Assert

        applied.Should().BeNull();
        var stored = AmberContext.SyncCells.Single();
        stored.Value.Should().BeEquivalentTo("old"u8.ToArray());
    }

    [TestMethod]
    public async Task CalculateUserUsedStorageInBytesAsync_MultipleCells_ReturnsSumOfSizes()
    {
        // Arrange

        var cellA = CreateCell("row-1", "000000000000001-00000001-device1", "aaa");
        var cellB = CreateCell("row-2", "000000000000001-00000001-device1", "bb");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [cellA, cellB],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Act

        var actual = await _syncCellRepository.CalculateUserUsedStorageInBytesAsync(_userId);

        // Assert

        actual.Should().Be(cellA.SizeInBytes + cellB.SizeInBytes);
    }

    [TestMethod]
    public async Task CalculateTotalUsedStorageInBytesAsync_CellsOfMultipleUsers_ReturnsSumAcrossUsers()
    {
        // Arrange

        var otherUser = UserTestUtils.CreateUser("other-user");
        await AmberContext.Users.AddAsync(otherUser);
        await AmberContext.SaveChangesAsync();

        var cellA = CreateCell("row-1", "000000000000001-00000001-device1", "aaa");
        var cellB = CreateCell("row-1", "000000000000001-00000001-device1", "bb");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [cellA],
            maxStoragePerUserInBytes: long.MaxValue
        );
        await _syncCellRepository.TryUpsertCellsAsync(
            otherUser.Id,
            [cellB],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Act

        var actual = await _syncCellRepository.CalculateTotalUsedStorageInBytesAsync();

        // Assert

        actual.Should().Be(cellA.SizeInBytes + cellB.SizeInBytes);
    }

    [TestMethod]
    public async Task GetCellsAfterServerSeqAsync_ValidInput_ReturnsCellsOrderedByServerSeq()
    {
        // Arrange

        var cellA = CreateCell("row-1", "000000000000001-00000001-device1", "a");
        var cellB = CreateCell("row-2", "000000000000001-00000001-device1", "b");
        var cellC = CreateCell("row-3", "000000000000001-00000001-device1", "c");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [cellA, cellB, cellC],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Act

        var actual = await _syncCellRepository.GetCellsAfterServerSeqAsync(
            _userId,
            sinceServerSeq: 1,
            pageSize: 10,
            maxPageSizeInBytes: long.MaxValue
        );

        // Assert

        actual.Cells.Select(c => c.RowId).Should().Equal("row-2", "row-3");
        actual.HasMore.Should().BeFalse();
    }

    [TestMethod]
    [DataRow(2, true)]
    [DataRow(3, false)]
    public async Task GetCellsAfterServerSeqAsync_PageSizeReached_HasMoreOnlyIfCellsFollow(
        int pageSize,
        bool expectedHasMore
    )
    {
        // Arrange

        await PushCellsAsync("a", "b", "c");

        // Act

        var actual = await _syncCellRepository.GetCellsAfterServerSeqAsync(
            _userId,
            sinceServerSeq: 0,
            pageSize,
            maxPageSizeInBytes: long.MaxValue
        );

        // Assert

        actual.Cells.Should().HaveCount(pageSize);
        actual.HasMore.Should().Be(expectedHasMore);
    }

    [TestMethod]
    [DataRow(0, 2)]
    [DataRow(-1, 1)]
    public async Task GetCellsAfterServerSeqAsync_ByteLimitAroundTwoCells_ReturnsOnlyCellsThatFit(
        int bytesOverTwoCells,
        int expectedCount
    )
    {
        // Arrange

        var cells = await PushCellsAsync("a", "b", "c");
        var limit = cells[0].SizeInBytes + cells[1].SizeInBytes + bytesOverTwoCells;

        // Act

        var actual = await _syncCellRepository.GetCellsAfterServerSeqAsync(
            _userId,
            sinceServerSeq: 0,
            pageSize: 10,
            maxPageSizeInBytes: limit
        );

        // Assert

        actual.Cells.Should().HaveCount(expectedCount);
        actual.HasMore.Should().BeTrue();
    }

    [TestMethod]
    public async Task GetCellsAfterServerSeqAsync_EveryCellAboveByteLimit_ReturnsThemOnePerPage()
    {
        // Arrange

        await PushCellsAsync("a", "b", "c");

        // Act

        var pages = new List<SyncCellsPage>();
        do
        {
            pages.Add(
                await _syncCellRepository.GetCellsAfterServerSeqAsync(
                    _userId,
                    sinceServerSeq: pages.Count == 0 ? 0 : pages[^1].Cells[^1].ServerSeq,
                    pageSize: 10,
                    maxPageSizeInBytes: 1
                )
            );
        } while (pages[^1].HasMore && pages.Count < 10);

        // Assert

        pages.Should().AllSatisfy(p => p.Cells.Should().ContainSingle());
        pages.Select(p => p.Cells[0].RowId).Should().Equal("row-1", "row-2", "row-3");
    }

    [TestMethod]
    public async Task GetCellsAfterServerSeqAsync_NoCellsAfterServerSeq_ReturnsEmptyLastPage()
    {
        // Arrange

        await PushCellsAsync("a");

        // Act

        var actual = await _syncCellRepository.GetCellsAfterServerSeqAsync(
            _userId,
            sinceServerSeq: 1,
            pageSize: 10,
            maxPageSizeInBytes: long.MaxValue
        );

        // Assert

        actual.Cells.Should().BeEmpty();
        actual.HasMore.Should().BeFalse();
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_TombstoneNewerThanStoredCells_DeletesThemAndKeepsTombstone()
    {
        // Arrange

        var title = CreateCell("row-1", "000000000000001-00000001-device1", "title");
        var body = CreateCell("row-1", "000000000000001-00000002-device1", "body", "body");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [title, body],
            maxStoragePerUserInBytes: long.MaxValue
        );

        var tombstone = CreateTombstone("row-1", "000000000000002-00000001-device1");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [tombstone],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        applied.Should().NotBeNull();
        var stored = AmberContext.SyncCells.Single();
        stored.Id.Column.Should().Be(SyncCell.DeletedColumn);
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_CellOlderThanStoredTombstone_DiscardsCell()
    {
        // Arrange

        var tombstone = CreateTombstone("row-1", "000000000000002-00000001-device1");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [tombstone],
            maxStoragePerUserInBytes: long.MaxValue
        );

        var stale = CreateCell("row-1", "000000000000001-00000001-device1", "stale");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [stale],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        applied.Should().NotBeNull();
        var stored = AmberContext.SyncCells.Single();
        stored.Id.Column.Should().Be(SyncCell.DeletedColumn);
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_BatchWithTombstone_KeepsOnlyCellsNewerThanIt()
    {
        // Arrange

        var older = CreateCell("row-1", "000000000000001-00000001-device1", "old");
        var tombstone = CreateTombstone("row-1", "000000000000002-00000001-device1");
        var newer = CreateCell("row-1", "000000000000003-00000001-device1", "new", "body");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [older, tombstone, newer],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        applied.Should().NotBeNull();
        AmberContext
            .SyncCells.Select(c => c.Column)
            .Should()
            .BeEquivalentTo([SyncCell.DeletedColumn, "body"]);
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_BatchWithTombstoneAndNewerOverwrite_KeepsOverwriteAndDropsOtherCells()
    {
        // Arrange

        var title = CreateCell("row-1", "000000000000001-00000001-device1", "old title");
        var body = CreateCell("row-1", "000000000000001-00000002-device1", "body", "body");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [title, body],
            maxStoragePerUserInBytes: long.MaxValue
        );

        var tombstone = CreateTombstone("row-1", "000000000000002-00000001-device1");
        var newerTitle = CreateCell("row-1", "000000000000003-00000001-device1", "new title");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [newerTitle, tombstone],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        applied.Should().NotBeNull();
        var stored = AmberContext.SyncCells.OrderBy(c => c.ServerSeq).ToList();
        stored.Select(c => c.Column).Should().Equal(SyncCell.DeletedColumn, "title");
        stored[1].Value.Should().BeEquivalentTo("new title"u8.ToArray());
        stored.Select(c => c.ServerSeq).Should().Equal(3, 4);
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_TombstoneOlderThanStoredCell_KeepsCell()
    {
        // Arrange

        var newer = CreateCell("row-1", "000000000000003-00000001-device1", "new");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [newer],
            maxStoragePerUserInBytes: long.MaxValue
        );

        var tombstone = CreateTombstone("row-1", "000000000000002-00000001-device1");

        // Act

        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [tombstone],
            maxStoragePerUserInBytes: long.MaxValue
        );

        // Assert

        AmberContext
            .SyncCells.Select(c => c.Column)
            .Should()
            .BeEquivalentTo([SyncCell.DeletedColumn, "title"]);
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_InsertOverwriteAndTombstone_KeepsCountersEqualToStoredCells()
    {
        // Arrange

        var title = CreateCell("row-1", "000000000000001-00000001-device1", "a long title");
        var body = CreateCell("row-1", "000000000000001-00000002-device1", "body", "body");
        var otherRow = CreateCell("row-2", "000000000000001-00000003-device1", "other");
        var shorterTitle = CreateCell("row-1", "000000000000002-00000001-device1", "short");
        var tombstone = CreateTombstone("row-1", "000000000000003-00000001-device1");

        // Act

        SyncCell[][] batches =
        [
            [title, body, otherRow],
            [shorterTitle],
            [tombstone],
        ];
        foreach (var batch in batches)
        {
            await _syncCellRepository.TryUpsertCellsAsync(
                _userId,
                batch,
                maxStoragePerUserInBytes: long.MaxValue
            );
        }

        // Assert

        var state = AmberContext.UserSyncStates.AsNoTracking().Single();
        state.UsedStorageInBytes.Should().Be(AmberContext.SyncCells.Sum(c => c.SizeInBytes));
        state.LastServerSeq.Should().Be(AmberContext.SyncCells.Max(c => c.ServerSeq));
        state.LastWrittenAt.Should().Be(AmberContext.SyncCells.Max(c => c.WrittenAt));
    }

    [TestMethod]
    public async Task TryUpsertCellsAsync_BatchExceedsStorageLimit_LeavesCountersUnchanged()
    {
        // Arrange

        var cell = CreateCell("row-1", "000000000000001-00000001-device1", "aaa");
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [cell],
            maxStoragePerUserInBytes: long.MaxValue
        );

        var tooLarge = CreateCell("row-2", "000000000000002-00000001-device1", "bbb");

        // Act

        var applied = await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [tooLarge],
            maxStoragePerUserInBytes: cell.SizeInBytes
        );

        // Assert

        applied.Should().BeNull();
        var state = AmberContext.UserSyncStates.AsNoTracking().Single();
        state.LastServerSeq.Should().Be(1);
        state.UsedStorageInBytes.Should().Be(cell.SizeInBytes);
    }

    /// <summary>Pushes one cell per value, as row-1, row-2 and so on.</summary>
    private async Task<List<SyncCell>> PushCellsAsync(params string[] values)
    {
        var cells = values
            .Select((v, i) => CreateCell($"row-{i + 1}", "000000000000001-00000001-device1", v))
            .ToList();
        await _syncCellRepository.TryUpsertCellsAsync(
            _userId,
            [.. cells],
            maxStoragePerUserInBytes: long.MaxValue
        );
        return cells;
    }

    private SyncCell CreateCell(string rowId, string hlc, string value, string column = "title") =>
        new(
            new SyncCellId(_userId, "notes", rowId, column),
            System.Text.Encoding.UTF8.GetBytes(value),
            new Hlc(hlc),
            "device1"
        );

    private SyncCell CreateTombstone(string rowId, string hlc) =>
        new(
            new SyncCellId(_userId, "notes", rowId, SyncCell.DeletedColumn),
            null,
            new Hlc(hlc),
            "device1"
        );
}
