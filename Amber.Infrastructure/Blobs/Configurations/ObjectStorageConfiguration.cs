namespace Amber.Infrastructure.Blobs.Configurations;

/// <summary>
/// The S3-compatible bucket holding blobs (Hetzner Object Storage in production), bound from the
/// <c>ObjectStorage</c> section. The key needs object read, write and delete on this bucket, and
/// listing of its objects and multipart uploads: deleting a user lists everything under their
/// prefix, and without list rights storage answers a missing object with 403 instead of 404.
/// </summary>
public class ObjectStorageConfiguration
{
    /// <summary>E.g. <c>https://hel1.your-objectstorage.com</c>. Its host decides where the files are stored.</summary>
    public string ServiceUrl { get; init; } = null!;

    /// <summary>E.g. <c>hel1</c>; only signed into every request and URL, so it must match the endpoint.</summary>
    public string Region { get; init; } = null!;

    public string BucketName { get; init; } = null!;

    /// <summary>
    /// Path-style URLs (<c>host/bucket/key</c>) in place of virtual-hosted ones
    /// (<c>bucket.host/key</c>). Off for Hetzner, which documents presigned URLs only
    /// virtual-hosted; on for local storage, as <c>bucket.localhost</c> doesn't resolve.
    /// </summary>
    public bool ForcePathStyle { get; init; }
    public string AccessKey { get; init; } = null!;
    public string SecretKey { get; init; } = null!;

    /// <summary>
    /// How long one attempt at a storage call may take. Some calls run while a request holds a
    /// database connection (deleting a user's files), so a slow storage mustn't hold it for minutes.
    /// </summary>
    public int RequestTimeoutInSeconds { get; init; }

    /// <summary>Retries after a failed attempt, so a call takes at most this plus one attempts.</summary>
    public int MaxRetries { get; init; }
}
