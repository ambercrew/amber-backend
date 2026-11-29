using Amber.Application.Users.Dto;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Users.Commands.StartUserSession;

public record StartUserSessionCommand(Guid UserId) : ICommand<UserSessionDto>;
