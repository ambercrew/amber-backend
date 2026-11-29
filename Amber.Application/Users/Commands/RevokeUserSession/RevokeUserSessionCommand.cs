using LiteBus.Commands.Abstractions;

namespace Amber.Application.Users.Commands.RevokeUserSession;

public record RevokeUserSessionCommand(Guid UserId, Guid SessionId) : ICommand;
