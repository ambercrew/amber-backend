using Amber.Application.Users.Dto;
using Amber.Domain.Users.ValueObjects;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Users.Commands.StartUserSession;

public record StartUserSessionCommand(UserId UserId) : ICommand<UserSessionDto>;
