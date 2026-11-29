using Amber.Application.Sync.Commands;
using Amber.Application.Sync.Dto;
using Amber.Application.Sync.Queries.PullChangesQuery;
using Amber.WebApi.Extensions;
using Amber.WebApi.Sync.Protos;
using Google.Protobuf;
using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Amber.WebApi.Sync;

[Authorize(Roles = Constants.Roles.VerifiedUser)]
[ApiController]
[Route(Constants.RouteTemplate)]
public class SyncController(IQueryMediator queryMediator, ICommandMediator commandMediator)
    : ControllerBase
{
    [HttpPost("push")]
    [Consumes("application/x-protobuf")]
    [Produces("application/x-protobuf")]
    [RequestSizeLimit(Constants.Sync.MaxPushRequestBytes)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status507InsufficientStorage)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<IActionResult> PushAsync(CancellationToken cancellationToken)
    {
        // Kept as one expression so neither the raw body nor the parsed batch is held in a
        // local across the command's await; only the DTOs stay alive while it runs.
        var cells = ToCellChangeDtos(await ReadChangeBatchAsync(cancellationToken));

        var userId = this.GetSignedInUserId();

        var pushed = await commandMediator.SendAsync(
            new PushChangesCommand(cells, userId),
            cancellationToken
        );

        // Lets the client skip pulling its own cells back.
        var response = new PushResponse
        {
            PreviousServerSeq = pushed.PreviousServerSeq,
            LastServerSeq = pushed.LastServerSeq,
        };
        return File(response.ToByteArray(), "application/x-protobuf");
    }

    [HttpGet("pull")]
    [Produces("application/x-protobuf")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<IActionResult> PullAsync(
        [FromQuery] long sinceServerSeq,
        CancellationToken cancellationToken
    )
    {
        var userId = this.GetSignedInUserId();

        var page = await queryMediator.QueryAsync(
            new PullChangesQuery(sinceServerSeq, userId),
            cancellationToken
        );

        var response = new PullResponse
        {
            NextServerSeq = page.NextServerSeq,
            HasMore = page.HasMore,
        };
        response.Cells.AddRange(
            page.Cells.Select(cell =>
            {
                var change = new CellChange
                {
                    Tbl = cell.Table,
                    RowId = cell.RowId,
                    Col = cell.Column,
                    Hlc = cell.Hlc,
                    DeviceId = cell.DeviceId,
                };

                if (cell.Value is not null)
                {
                    change.Value = ByteString.CopyFrom(cell.Value);
                }

                return change;
            })
        );

        return File(response.ToByteArray(), "application/x-protobuf");
    }

    private async Task<ChangeBatch> ReadChangeBatchAsync(CancellationToken cancellationToken)
    {
        // Request.Body can't be read synchronously, so buffer it first, then parse from the
        // stream's own buffer rather than a ToArray() copy.
        using var memoryStream = new MemoryStream();
        await Request.Body.CopyToAsync(memoryStream, cancellationToken);

        return ChangeBatch.Parser.ParseFrom(memoryStream.GetBuffer(), 0, (int)memoryStream.Length);
    }

    private static List<CellChangeDto> ToCellChangeDtos(ChangeBatch batch) =>
        [
            .. batch.Cells.Select(cell => new CellChangeDto(
                cell.Tbl,
                cell.RowId,
                cell.Col,
                cell.HasValue ? cell.Value.ToByteArray() : null,
                cell.Hlc,
                cell.DeviceId
            )),
        ];
}
