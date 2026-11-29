using Amber.Application.Users.Dto;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Users.Commands.RefreshUserSession;

public record RefreshUserSessionCommand(string RefreshToken) : ICommand<RefreshedUserSessionDto>;
