using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;
using LiteBus.Commands.Abstractions;

namespace Amber.Application.Blobs.Commands.DeleteBlob;

/// <summary>
/// Deletes a blob from storage for good, or aborts its pending upload, and frees its space. Deleting
/// a blob that doesn't exist does nothing.
/// </summary>
public record DeleteBlobCommand(UserId UserId, BlobHash Hash) : ICommand;
