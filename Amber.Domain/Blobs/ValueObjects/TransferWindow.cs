using System.Diagnostics.CodeAnalysis;
using Amber.Domain.Common;

namespace Amber.Domain.Blobs.ValueObjects;

/// <summary>
/// The bytes transferred in the current fixed window, checked against a limit per window that the
/// caller passes in. A new window starts with the first bytes recorded after the last one ended.
/// </summary>
public class TransferWindow : ValueObject
{
    public static readonly TransferWindow Empty = new(null, 0);

    public TransferWindow(DateTime? startedAt, long bytes)
    {
        StartedAt = startedAt;
        Bytes = bytes;
    }

    /// <summary>When the current window started; null before the first bytes are recorded.</summary>
    public DateTime? StartedAt { get; init; }

    public long Bytes { get; init; }

    /// <summary>
    /// Counts <paramref name="bytes"/> unless that would exceed <paramref name="maxBytesPerWindow"/>
    /// per <paramref name="window"/>. A refusal counts nothing.
    /// </summary>
    public bool TryRecord(
        long bytes,
        long maxBytesPerWindow,
        TimeSpan window,
        DateTime now,
        [NotNullWhen(true)] out TransferWindow? recorded
    )
    {
        var current =
            StartedAt is { } start && now - start < window ? this : new TransferWindow(now, 0);

        recorded =
            current.Bytes + bytes > maxBytesPerWindow
                ? null
                : new TransferWindow(current.StartedAt, current.Bytes + bytes);
        return recorded is not null;
    }

    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return StartedAt!;
        yield return Bytes;
    }
}
