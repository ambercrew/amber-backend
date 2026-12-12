using Amber.Application.Blobs.Dto;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Blobs.Commands.CreateBlobDownloadUrl;

/// <summary>
/// A short-lived URL to download a ready blob. A command rather than a query, as it counts the
/// download against the user's download limit.
/// </summary>
public record CreateBlobDownloadUrlCommand(UserId UserId, BlobHash Hash)
    : ICommand<BlobDownloadDto>;
