using Amber.Application.Sync.Dto;
using Amber.Domain.Sync.Configurations;
using Amber.Domain.Sync.Entities;
using Amber.Domain.Sync.Repositories;
using Amber.Domain.Sync.ValueObjects;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Sync.Commands;

public class PushChangesCommandHandler(
    ISyncCellRepository syncCellRepository,
    SyncConfiguration syncConfiguration
) : ICommandHandler<PushChangesCommand, PushedChangesDto>
{
    public async Task<PushedChangesDto> HandleAsync(
        PushChangesCommand command,
        CancellationToken cancellationToken = default
    )
    {
        var cells = command
            .Cells.Select(dto => new SyncCell(
                id: new SyncCellId(command.UserId, dto.Table, dto.RowId, dto.Column),
                value: dto.Value,
                hlc: new Hlc(dto.Hlc),
                deviceId: dto.DeviceId
            ))
            .ToList();

        var pushed = await syncCellRepository.TryUpsertCellsAsync(
            command.UserId,
            cells,
            syncConfiguration.MaxSyncCellsStoragePerUserInBytes,
            cancellationToken
        );

        if (pushed is null)
        {
            throw new InsufficientStorageException(
                "Your storage for notes and cards is full. Delete some notes or cards to keep syncing."
            );
        }

        return new PushedChangesDto(pushed.Previous, pushed.Last);
    }
}
