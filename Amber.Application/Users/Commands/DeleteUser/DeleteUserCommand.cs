using Amber.Domain.Users.ValueObjects;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Users.Commands.DeleteUser;

public record DeleteUserCommand(UserId UserId) : ICommand;
