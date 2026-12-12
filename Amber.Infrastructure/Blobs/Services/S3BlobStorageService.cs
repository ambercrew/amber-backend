using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using Amber.Application.Blobs.Services;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Blobs.Configurations;

namespace Amber.Infrastructure.Blobs.Services;

/// <summary>
/// <see cref="IBlobStorageService"/> over any S3-compatible object storage, through the shared
/// <see cref="IAmazonS3"/> client registered in <c>Program.cs</c>.
/// </summary>
public class S3BlobStorageService(IAmazonS3 s3, ObjectStorageConfiguration configuration)
    : IBlobStorageService
{
    // Object storage's page size for listing parts, objects and uploads, and its DeleteObjects cap.
    private const int PageSize = 1000;

    private string Bucket => configuration.BucketName;

    private Protocol UrlProtocol =>
        configuration.ServiceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? Protocol.HTTP
            : Protocol.HTTPS;

    public async Task<string> StartMultipartUploadAsync(
        BlobStorageKey key,
        CancellationToken cancellationToken = default
    )
    {
        var response = await s3.InitiateMultipartUploadAsync(
            new InitiateMultipartUploadRequest { BucketName = Bucket, Key = key.Value },
            cancellationToken
        );
        return response.UploadId;
    }

    public Task<string> CreateUploadPartUrlAsync(
        BlobStorageKey key,
        string uploadId,
        int partNumber,
        long sizeInBytes,
        DateTime expiresAt
    )
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = Bucket,
            Key = key.Value,
            Verb = HttpVerb.PUT,
            UploadId = uploadId,
            PartNumber = partNumber,
            Expires = expiresAt,
            Protocol = UrlProtocol,
        };
        // Part of the signature, so storage refuses a body of any other size.
        request.Headers.ContentLength = sizeInBytes;
        return s3.GetPreSignedURLAsync(request);
    }

    public async Task<IReadOnlyList<UploadedBlobPart>?> ListUploadedPartsIfExistsAsync(
        BlobStorageKey key,
        string uploadId,
        CancellationToken cancellationToken = default
    )
    {
        var parts = new List<UploadedBlobPart>();
        string? marker = null;
        try
        {
            while (true)
            {
                var response = await s3.ListPartsAsync(
                    new ListPartsRequest
                    {
                        BucketName = Bucket,
                        Key = key.Value,
                        UploadId = uploadId,
                        MaxParts = PageSize,
                        PartNumberMarker = marker,
                    },
                    cancellationToken
                );

                parts.AddRange(
                    (response.Parts ?? []).Select(p => new UploadedBlobPart(
                        p.PartNumber ?? 0,
                        p.Size ?? 0,
                        p.ETag
                    ))
                );

                if (response.IsTruncated != true)
                {
                    return parts.OrderBy(p => p.PartNumber).ToList();
                }

                marker = response.NextPartNumberMarker?.ToString();
            }
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchUpload")
        {
            return null;
        }
    }

    public async Task<bool> CompleteMultipartUploadIfExistsAsync(
        BlobStorageKey key,
        string uploadId,
        IReadOnlyList<UploadedBlobPart> parts,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            await s3.CompleteMultipartUploadAsync(
                new CompleteMultipartUploadRequest
                {
                    BucketName = Bucket,
                    Key = key.Value,
                    UploadId = uploadId,
                    PartETags = parts.Select(p => new PartETag(p.PartNumber, p.ETag)).ToList(),
                },
                cancellationToken
            );
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchUpload")
        {
            return false;
        }
    }

    public Task AbortMultipartUploadAsync(
        BlobStorageKey key,
        string uploadId,
        CancellationToken cancellationToken = default
    ) => AbortMultipartUploadAsync(key.Value, uploadId, cancellationToken);

    /// <summary>Takes the key as listed by storage, when aborting a user's uploads.</summary>
    private async Task AbortMultipartUploadAsync(
        string key,
        string uploadId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await s3.AbortMultipartUploadAsync(
                new AbortMultipartUploadRequest
                {
                    BucketName = Bucket,
                    Key = key,
                    UploadId = uploadId,
                },
                cancellationToken
            );
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchUpload")
        {
            // Already aborted, completed or expired.
        }
    }

    public async Task<long?> GetObjectSizeIfExistsAsync(
        BlobStorageKey key,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var metadata = await s3.GetObjectMetadataAsync(
                new GetObjectMetadataRequest { BucketName = Bucket, Key = key.Value },
                cancellationToken
            );
            return metadata.ContentLength;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task<string> CreateDownloadUrlAsync(BlobStorageKey key, DateTime expiresAt)
    {
        var request = new GetPreSignedUrlRequest
        {
            BucketName = Bucket,
            Key = key.Value,
            Verb = HttpVerb.GET,
            Expires = expiresAt,
            Protocol = UrlProtocol,
        };
        // Never rendered inline, so an uploaded HTML or SVG file can't run as a page. The type isn't
        // known here: the app keeps it with the asset, in a sync cell.
        request.ResponseHeaderOverrides.ContentType = "application/octet-stream";
        request.ResponseHeaderOverrides.ContentDisposition = "attachment";
        return s3.GetPreSignedURLAsync(request);
    }

    public async Task DeleteObjectAsync(
        BlobStorageKey key,
        CancellationToken cancellationToken = default
    )
    {
        // S3 answers a delete of a missing key with success.
        await s3.DeleteObjectAsync(
            new DeleteObjectRequest { BucketName = Bucket, Key = key.Value },
            cancellationToken
        );
    }

    public async Task DeleteAllForUserAsync(
        UserId userId,
        CancellationToken cancellationToken = default
    )
    {
        var prefix = BlobStorageKey.PrefixFor(userId);
        await AbortUploadsWithPrefixAsync(prefix, cancellationToken);

        string? continuationToken = null;
        do
        {
            var page = await s3.ListObjectsV2Async(
                new ListObjectsV2Request
                {
                    BucketName = Bucket,
                    Prefix = prefix,
                    MaxKeys = PageSize,
                    ContinuationToken = continuationToken,
                },
                cancellationToken
            );

            var objects = page.S3Objects ?? [];
            if (objects.Count > 0)
            {
                var response = await s3.DeleteObjectsAsync(
                    new DeleteObjectsRequest
                    {
                        BucketName = Bucket,
                        Objects = objects.Select(o => new KeyVersion { Key = o.Key }).ToList(),
                        Quiet = true,
                    },
                    cancellationToken
                );
                if (response.DeleteErrors is { Count: > 0 } errors)
                {
                    throw new BlobStorageUnavailableException(
                        "Your stored files couldn't be deleted. Please try again later.",
                        new InvalidOperationException(
                            $"Failed to delete {errors.Count} object(s) under '{prefix}': {errors[0].Code} {errors[0].Message}"
                        )
                    );
                }
            }

            continuationToken = page.IsTruncated == true ? page.NextContinuationToken : null;
        } while (continuationToken is not null);
    }

    private async Task AbortUploadsWithPrefixAsync(
        string prefix,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            // Aborted uploads drop out of the listing, so the first page is re-read until empty.
            var page = await s3.ListMultipartUploadsAsync(
                new ListMultipartUploadsRequest
                {
                    BucketName = Bucket,
                    Prefix = prefix,
                    MaxUploads = PageSize,
                },
                cancellationToken
            );

            var uploads = page.MultipartUploads ?? [];
            foreach (var upload in uploads)
            {
                await AbortMultipartUploadAsync(upload.Key, upload.UploadId, cancellationToken);
            }

            if (uploads.Count == 0 || page.IsTruncated != true)
            {
                return;
            }
        }
    }
}
