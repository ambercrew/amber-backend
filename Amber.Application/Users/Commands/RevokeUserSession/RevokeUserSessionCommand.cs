using Amber.Domain.Users.ValueObjects;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Users.Commands.RevokeUserSession;

public record RevokeUserSessionCommand(UserId UserId, UserSessionId SessionId) : ICommand;
