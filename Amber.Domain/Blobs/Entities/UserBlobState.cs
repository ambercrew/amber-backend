using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Blobs.Entities;

/// <summary>
/// Per-user blob bookkeeping. Its row is locked by every change to the user's blobs, so quota checks
/// hold across API instances.
/// </summary>
public class UserBlobState
{
    // Private parameterless constructor for EF Core
    private UserBlobState() { }

    public UserBlobState(UserId userId)
    {
        UserId = userId;
    }

    public UserId UserId { get; init; }

    /// <summary>The size of the user's pending and ready blobs.</summary>
    public long UsedStorageInBytes { get; private set; }

    /// <summary>Bytes of download URLs issued.</summary>
    public TransferWindow Downloads { get; private set; } = TransferWindow.Empty;

    /// <summary>
    /// Bytes of uploads started. Never lowered by a delete or an abort, so cancelling uploads can't
    /// get around the limit.
    /// </summary>
    public TransferWindow Uploads { get; private set; } = TransferWindow.Empty;

    /// <summary>Reserves <paramref name="bytes"/> unless that would take the user past <paramref name="maxStorageInBytes"/>.</summary>
    public bool TryReserve(long bytes, long maxStorageInBytes)
    {
        if (UsedStorageInBytes + bytes > maxStorageInBytes)
        {
            return false;
        }

        UsedStorageInBytes += bytes;
        return true;
    }

    public void Release(long bytes)
    {
        UsedStorageInBytes = Math.Max(0, UsedStorageInBytes - bytes);
    }

    public bool TryRecordDownload(long bytes, long maxBytesPerWindow, TimeSpan window, DateTime now)
    {
        if (!Downloads.TryRecord(bytes, maxBytesPerWindow, window, now, out var recorded))
        {
            return false;
        }

        Downloads = recorded;
        return true;
    }

    public bool TryRecordUpload(long bytes, long maxBytesPerWindow, TimeSpan window, DateTime now)
    {
        if (!Uploads.TryRecord(bytes, maxBytesPerWindow, window, now, out var recorded))
        {
            return false;
        }

        Uploads = recorded;
        return true;
    }
}
