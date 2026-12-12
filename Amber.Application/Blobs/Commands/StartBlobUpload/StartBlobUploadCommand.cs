using Amber.Application.Blobs.Dto;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Blobs.Commands.StartBlobUpload;

/// <summary>
/// Starts uploading a blob, or resumes a pending upload of it with fresh URLs. If the user already
/// has the blob, nothing is uploaded.
/// </summary>
public record StartBlobUploadCommand(UserId UserId, BlobHash Hash, long SizeInBytes)
    : ICommand<BlobUploadDto>;
