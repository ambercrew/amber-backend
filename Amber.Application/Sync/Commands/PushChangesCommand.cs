using Amber.Application.Sync.Dto;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Sync.Commands;

public record PushChangesCommand(List<CellChangeDto> Cells, Guid UserId)
    : ICommand<PushedChangesDto>;
