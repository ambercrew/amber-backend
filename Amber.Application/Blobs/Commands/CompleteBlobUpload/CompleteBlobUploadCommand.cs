using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Blobs.Commands.CompleteBlobUpload;

/// <summary>Completes a blob's upload once all its parts are uploaded. Completing it again does nothing.</summary>
public record CompleteBlobUploadCommand(UserId UserId, BlobHash Hash) : ICommand;
