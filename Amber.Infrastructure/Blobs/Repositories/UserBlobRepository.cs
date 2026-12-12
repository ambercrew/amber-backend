using Amber.Application.Users.Commands;
using Amber.Domain.Blobs.Entities;
using Amber.Domain.Blobs.Repositories;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Npgsql;

namespace Amber.Infrastructure.Blobs.Repositories;

/// <summary>
/// Not a <c>UnitOfWorkRepositoryBase</c>: blobs are only saved inside <see cref="RunLockedAsync"/>,
/// so a public <c>SaveChangesAsync</c> would let a caller save them without the user's lock.
/// </summary>
public class UserBlobRepository(AmberContext amberContext) : IUserBlobRepository
{
    public async Task<T> RunLockedAsync<T>(
        UserId userId,
        Func<UserBlobState, Task<T>> action,
        CancellationToken cancellationToken = default
    )
    {
        if (TrackedBlobEntries().Any(e => e.State != EntityState.Unchanged))
        {
            throw new InvalidOperationException(
                "Blobs were changed outside RunLockedAsync, where their changes would be lost."
            );
        }

        // So blobs read before the lock are re-read fresh under it, not returned as they were.
        DetachBlobs();
        try
        {
            await using var transaction = await amberContext.Database.BeginTransactionAsync(
                cancellationToken
            );
            var state = await LockUserBlobStateAsync(userId, cancellationToken);
            amberContext.UserBlobStates.Attach(state);

            var result = await action(state);

            await amberContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        finally
        {
            // Also drops the changes of an action that threw, which the rollback already undid.
            DetachBlobs();
        }
    }

    private IEnumerable<EntityEntry> TrackedBlobEntries() =>
        amberContext.ChangeTracker.Entries().Where(e => e.Entity is UserBlob or UserBlobState);

    /// <summary>Only blobs, so whatever else the caller has loaded stays tracked.</summary>
    private void DetachBlobs()
    {
        foreach (var entry in TrackedBlobEntries().ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    /// <summary>
    /// Takes the user's blob-state row lock for the rest of the transaction, creating the row first
    /// if needed. A no-op upsert rather than SELECT ... FOR UPDATE, which SQLite (the tests) lacks,
    /// as <c>SyncCellRepository</c> does for pushes. A deleted user gets no row: either the EXISTS
    /// check finds no user, or, if the delete committed while this waited, the foreign key refuses it.
    /// </summary>
    private async Task<UserBlobState> LockUserBlobStateAsync(
        UserId userId,
        CancellationToken cancellationToken
    )
    {
        List<UserBlobState> states;
        try
        {
            states = await amberContext
                .UserBlobStates.FromSql(
                    $"""
                    INSERT INTO user_blob_states ("UserId", "UsedStorageInBytes", "Downloads_Bytes", "Uploads_Bytes")
                    SELECT {userId.Value}, 0, 0, 0
                    WHERE EXISTS (SELECT 1 FROM users WHERE "Id" = {userId.Value})
                    ON CONFLICT ("UserId") DO UPDATE
                    SET "UsedStorageInBytes" = user_blob_states."UsedStorageInBytes"
                    RETURNING "UserId", "UsedStorageInBytes", "Downloads_StartedAt", "Downloads_Bytes", "Uploads_StartedAt", "Uploads_Bytes"
                    """
                )
                .AsNoTracking()
                .ToListAsync(cancellationToken);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            throw new UserNotFoundException("User does not exist.", ex);
        }

        return states.SingleOrDefault() ?? throw new UserNotFoundException("User does not exist.");
    }

    public Task<UserBlob?> GetByHashIfExistsAsync(
        UserId userId,
        BlobHash hash,
        CancellationToken cancellationToken = default
    ) =>
        amberContext.UserBlobs.FirstOrDefaultAsync(
            b => b.UserId == userId && b.Hash == hash,
            cancellationToken
        );

    public Task<long> GetUsedStorageInBytesAsync(
        UserId userId,
        CancellationToken cancellationToken = default
    ) =>
        amberContext
            .UserBlobStates.Where(s => s.UserId == userId)
            .Select(s => s.UsedStorageInBytes)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IList<UserBlob>> GetPendingUploadsIssuedBeforeAsync(
        DateTime cutoff,
        int limit,
        CancellationToken cancellationToken = default
    ) =>
        await amberContext
            .UserBlobs.AsNoTracking()
            .Where(b => b.CompletedAt == null && b.UploadUrlsIssuedAt < cutoff)
            .OrderBy(b => b.UploadUrlsIssuedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(UserBlob blob) => await amberContext.UserBlobs.AddAsync(blob);

    public void Remove(UserBlob blob) => amberContext.UserBlobs.Remove(blob);

    public async Task RemoveAllForUserAsync(
        UserId userId,
        CancellationToken cancellationToken = default
    )
    {
        if (amberContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Blobs can only be removed inside RunLockedAsync.");
        }

        await amberContext
            .UserBlobs.Where(b => b.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
