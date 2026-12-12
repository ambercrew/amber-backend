namespace Amber.Application.Users.Dto;

/// <summary>
/// A user's cloud storage in two parts, each with its own limit. The app picks the labels it shows.
/// </summary>
/// <param name="SyncCells">Text, flashcards, review history; "Notes &amp; cards" to users.</param>
/// <param name="Blobs">Images and PDFs in object storage; "Files" to users.</param>
public record UserStorageDto(StorageUsageDto SyncCells, StorageUsageDto Blobs);

public record StorageUsageDto(long UsedInBytes, long MaxInBytes);
