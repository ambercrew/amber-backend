namespace Amber.Application.Blobs.Dto;

public record BlobDownloadDto(string Url, DateTime ExpiresAt, long SizeInBytes);
