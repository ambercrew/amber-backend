using Amber.Domain.Common.Interfaces;
using Amber.Domain.Users.Entities;

namespace Amber.Domain.Users.Services;

public interface IUserSignOutService : IDomainService
{
    /// <summary>
    /// Signs <paramref name="user" /> out on every device. Also saves the user's other pending
    /// changes, e.g. a new password.
    /// </summary>
    Task SignOutEverywhereAsync(User user);
}
