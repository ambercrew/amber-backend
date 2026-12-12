using Amber.Application.Blobs.Commands.CompleteBlobUpload;
using Amber.Application.Blobs.Commands.CreateBlobDownloadUrl;
using Amber.Application.Blobs.Commands.DeleteBlob;
using Amber.Application.Blobs.Commands.StartBlobUpload;
using Amber.Application.Blobs.Dto;
using Amber.Domain.Blobs.ValueObjects;
using Amber.WebApi.Blobs.Dto;
using Amber.WebApi.Extensions;
using LiteBus.Commands.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Amber.WebApi.Blobs;

/// <summary>
/// Files kept in object storage, named by their content's SHA-256. The bytes go straight between the
/// client and storage through the presigned URLs these endpoints hand out.
/// </summary>
[Authorize(Roles = Constants.Roles.VerifiedUser)]
[ApiController]
[Route(Constants.RouteTemplate)]
public class BlobsController(ICommandMediator commandMediator) : ControllerBase
{
    [HttpPost("{sha256}/upload")]
    [ProducesResponseType<BlobUploadDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status507InsufficientStorage)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<BlobUploadDto> StartUploadAsync(
        string sha256,
        StartBlobUploadRequestDto dto,
        CancellationToken cancellationToken
    ) =>
        await commandMediator.SendAsync(
            new StartBlobUploadCommand(
                this.GetSignedInUserId(),
                new BlobHash(sha256),
                dto.SizeInBytes
            ),
            cancellationToken
        );

    [HttpPost("{sha256}/complete")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status410Gone)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<IActionResult> CompleteUploadAsync(
        string sha256,
        CancellationToken cancellationToken
    )
    {
        await commandMediator.SendAsync(
            new CompleteBlobUploadCommand(this.GetSignedInUserId(), new BlobHash(sha256)),
            cancellationToken
        );
        return NoContent();
    }

    [HttpGet("{sha256}/download")]
    [ProducesResponseType<BlobDownloadDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<BlobDownloadDto> CreateDownloadUrlAsync(
        string sha256,
        CancellationToken cancellationToken
    ) =>
        await commandMediator.SendAsync(
            new CreateBlobDownloadUrlCommand(this.GetSignedInUserId(), new BlobHash(sha256)),
            cancellationToken
        );

    [HttpDelete("{sha256}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<IActionResult> DeleteAsync(string sha256, CancellationToken cancellationToken)
    {
        await commandMediator.SendAsync(
            new DeleteBlobCommand(this.GetSignedInUserId(), new BlobHash(sha256)),
            cancellationToken
        );
        return NoContent();
    }
}
