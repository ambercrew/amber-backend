using Amber.Domain.Users.Entities;
using Amber.Domain.Users.Repositories;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Common;
using Amber.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace Amber.Infrastructure.Users.Repositories;

public class UserRepository(AmberContext amberContext)
    : UnitOfWorkRepositoryBase(amberContext),
        IUserRepository
{
    public Task<bool> IsEmailUsedAsync(Email email) =>
        AmberContext.Users.AnyAsync(user => user.Email.Value == email.Value);

    public Task<bool> IsUsernameUsedAsync(Username username) =>
        AmberContext.Users.AnyAsync(user => user.Username.Value == username.Value);

    public Task<User?> GetUserByUsernameIfExistsAsync(Username username) =>
        AmberContext.Users.FirstOrDefaultAsync(user => user.Username.Value == username.Value);

    public Task<User> GetUserByUsernameAsync(Username username) =>
        AmberContext.Users.SingleAsync(user => user.Username.Value == username.Value);

    public Task<User?> GetUserByEmailIfExistsAsync(Email email) =>
        AmberContext.Users.FirstOrDefaultAsync(user => user.Email.Value == email.Value);

    public Task<User?> GetUserByGoogleIdIfExistsAsync(string googleId) =>
        AmberContext.Users.FirstOrDefaultAsync(user => user.GoogleId == googleId);

    public async Task AddAsync(User user) => await AmberContext.Users.AddAsync(user);

    public Task<User> GetUserByIdAsync(UserId id) =>
        AmberContext.Users.SingleAsync(user => user.Id == id);

    public Task<int> DeleteUserByIdAsync(UserId id) =>
        AmberContext.Users.Where(u => u.Id == id).ExecuteDeleteAsync();

    public async Task<IList<UserId>> GetInactiveUsersAsync(
        DateTime cutoffDate,
        CancellationToken cancellationToken = default
    )
    {
        var usersWithSyncCells =
            from syncCell in AmberContext.SyncCells
            group syncCell by syncCell.UserId into g
            where g.Max(c => c.WrittenAt) < cutoffDate
            select g.Key;

        var usersWithNoSyncCells =
            from user in AmberContext.Users
            where user.RegistrationDate < cutoffDate
#pragma warning disable VSTHRD103 // Translated to SQL NOT EXISTS, so it never blocks.
            where !AmberContext.SyncCells.Any(syncCell => syncCell.UserId == user.Id)
#pragma warning restore VSTHRD103
            select user.Id;

        return await usersWithSyncCells.Concat(usersWithNoSyncCells).ToListAsync(cancellationToken);
    }
}
