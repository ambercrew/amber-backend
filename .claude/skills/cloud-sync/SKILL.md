---
name: cloud-sync
description: >
    How the backend side of Amber's cloud sync works and how to change it. Use when touching
    `POST api/v1/sync/push` or `GET api/v1/sync/pull`, `SyncController`, `PushChangesCommand`,
    `PullChangesQuery`, `ISyncCellRepository`/`SyncCellRepository`, `SyncCell`, `SyncCellId`,
    `Hlc`, `UserSyncState`, `PushedServerSeqs`, `change_batch.proto`, per-user storage limits or
    the `amber.sync.storage.used` metric. Not for sign-in or sessions (`auth-sessions`).
---

# Cloud sync

The server half of the desktop app's offline-first, cell-level sync (its engine is in
`~/projects/amber/src-tauri/src/sync/`). The server stores each user's **cells** and hands them
out in order; it never interprets their values. Conflicts resolve last-write-wins by `Hlc`.

## Model

- A `SyncCell` is one column of one row of one table, keyed by `(UserId, Table, RowId, Column)`.
  `SyncCellId` bundles that key for domain code but isn't EF-mapped, since EF Core can't key on a
  complex property: the four parts stay flat columns. Use `.Id.*` only on materialized collections,
  never inside an `IQueryable`.
- Column `__deleted` (`SyncCell.DeletedColumn`) is a row's tombstone; `__row`
  (`SyncCell.RowColumn`) carries a whole row as one payload for tables synced by row.
- `Hlc` is `"{physical_ms}-{counter_hex}-{device_id}"`, **not zero-padded**: compare with
  `Hlc.IsAfter`, which goes part by part, never by string comparison or in SQL.
- `ServerSeq` is per user, strictly increasing and the pull cursor; `(UserId, ServerSeq)` is
  unique. It advances only when a cell is actually written.
- `UserSyncState` (one row per user) holds `LastServerSeq`, `UsedStorageInBytes` and
  `LastWrittenAt`. All must change in the same transaction as the cells they describe.

## Push (`SyncCellRepository.TryUpsertCellsAsync`)

One transaction, in this order:

1. **Lock** the user's `UserSyncState` row with `INSERT … ON CONFLICT DO UPDATE … RETURNING`
   (`LockUserSyncStateAsync`). A no-op update rather than `SELECT … FOR UPDATE`, which SQLite (the
   tests) lacks. This serializes one user's pushes across every API instance.
2. **Dedupe** the batch per key, keeping the latest `Hlc`.
3. **Load** the touched rows' stored cells, every column but without values, to compare HLCs.
4. **Decide** each write, tombstones first: a cell must be after the stored one, and a non-tombstone
   after its row's tombstone. A new tombstone also drops the row's older stored cells, so a deleted
   row's payloads (a whole PDF, say) aren't kept and re-sent to every device.
5. **Check storage** before writing anything: a push that would grow the user past
   `SyncConfiguration.MaxSyncCellsStoragePerUserInBytes` returns `null` (→ `InsufficientStorageException`,
   507). A push that doesn't grow storage always goes through, even for a user over the limit.
6. **Write** with consecutive `ServerSeq`s, update the counters, one `SaveChangesAsync`, commit, then
   detach everything so a later push on the same context can attach its own instances.

It returns the unbroken run of seqs it wrote (`PushedServerSeqs` → protobuf `PushResponse`), which
the client uses to skip pulling its own cells back. Anything that breaks that run (a write outside
this method, a second save in it) breaks the client's skip.

## Pull

`GetCellsAfterServerSeqAsync` returns up to `SyncConfiguration.SyncCellsPageSize` cells with
`ServerSeq > sinceServerSeq`, ordered by it. `HasMore` is "the page is full", so a client may make
one extra empty request; `NextServerSeq` is the last cell's seq. Every page is a request against the
global rate limit, so a small page makes a new device's first sync slow. Pages are limited by count
only, not bytes: large content belongs in blobs. A file's size decides for good, as its content never
changes: from `BlobConfiguration.MinBlobSizeInBytes` (64 KB, what object storage bills at least) it's
a blob, and the server refuses smaller ones, which sync as cells.

## Rules

- **The wire format is shared.** `Amber.WebApi/Sync/Protos/change_batch.proto` must match the
  desktop app's `src-tauri/protobuff/sync_objects.proto` field for field. Change both together,
  only add fields with new numbers, and never renumber or reuse one.
- **The user always comes from the token** (`GetSignedInUserId()`), never from the request. Sync
  needs the `VerifiedUser` role.
- **Storage accounting:** `SyncCell.ComputeSize` estimates every stored field, and
  `UsedStorageInBytes` is the running sum. Changing `ComputeSize` makes existing counters wrong,
  so it needs a migration that recomputes them.
- **Shown to users** as "Notes & cards" (cells) next to "Files" (blobs), each with its own limit:
  `GET /user/storage` (`GetUserStorageQuery`) returns both. Only text users read (error messages, the
  app, the terms) uses those words, as "storage for notes and cards" and "storage for files" in
  messages; code, settings and the API say sync cells and blobs.
- **Memory:** a push can be up to `Constants.Sync.MaxPushRequestBytes` (64 MiB, above the app's
  30 MiB batch cap). `PushAsync` parses straight from the buffered body and keeps neither it nor
  the parsed batch alive across the command's `await`; keep it that way.
- **`UserSyncState.LastWrittenAt`** is what `InactiveUserCleanupJob` reads to find the users it
  deletes, so every write must set it (`ApplyPush`), to the cells' `WrittenAt`. Null means never
  synced, and the registration date counts instead.
- `SyncStorageMetricsJob` publishes the total stored bytes as `amber.sync.storage.used` (meter
  `Amber.Sync`); `ops/alerts.md` builds alerts on it.

## Testing

`SyncCellRepositoryTests` run the real push and pull against SQLite. After changing push, pull or
the wire format, also run the desktop app's live test
(`~/projects/amber/src-tauri/src/sync/implementations/sqlite_sync_store/tests/live_backend.rs`; its header has the
command) against a locally running backend.
