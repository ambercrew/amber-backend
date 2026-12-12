namespace Amber.Application.Blobs.Dto;

/// <summary>
/// Where to upload a blob's parts. <see cref="IsReady"/> means the user already has the blob, so
/// there's nothing to upload and <see cref="PartUrls"/> is empty.
/// </summary>
public record BlobUploadDto(
    bool IsReady,
    long PartSizeInBytes,
    IReadOnlyList<BlobPartUploadUrlDto> PartUrls,
    DateTime? UrlsExpireAt
);

public record BlobPartUploadUrlDto(int PartNumber, string Url);
