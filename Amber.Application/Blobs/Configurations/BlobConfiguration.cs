namespace Amber.Application.Blobs.Configurations;

/// <summary>Limits on users' blobs, bound from the <c>SyncConfigurations:Blobs</c> section.</summary>
public class BlobConfiguration
{
    /// <summary>
    /// The most a user's pending and ready blobs can take up in object storage, shown to them as
    /// "Files". One blob may use all of it.
    /// </summary>
    public long MaxBlobStoragePerUserInBytes { get; init; }

    /// <summary>
    /// Smaller files sync as cells instead. Object storage bills every object as at least 64 KB, and
    /// this way <see cref="MaxBlobStoragePerUserInBytes"/> also bounds how many blobs a user can have.
    /// </summary>
    public long MinBlobSizeInBytes { get; init; }

    /// <summary>
    /// Caps bytes of uploads started per 24-hour window, so deleting and re-uploading can't churn
    /// storage. Cancelled and deleted uploads still count.
    /// </summary>
    public long MaxUploadedBytesPerDay { get; init; }

    /// <summary>
    /// Caps bytes of download URLs issued per 30-day window, which limits using storage as file
    /// hosting. It counts each URL once, though it can be fetched again until it expires.
    /// </summary>
    public long MaxDownloadedBytesPer30Days { get; init; }

    /// <summary>
    /// Every part but the last has this size. Object storage needs at least 5 MiB. Changing it
    /// breaks unfinished uploads of more than one part, which are checked against the new size.
    /// </summary>
    public long UploadPartSizeInBytes { get; init; }

    public int UploadUrlLifetimeInMinutes { get; init; }

    /// <summary>
    /// An upload not completed this long after its URLs were last issued is aborted and its
    /// reservation released. Must exceed <see cref="UploadUrlLifetimeInMinutes"/>.
    /// </summary>
    public int PendingUploadLifetimeInHours { get; init; }

    public int DownloadUrlLifetimeInMinutes { get; init; }
}
