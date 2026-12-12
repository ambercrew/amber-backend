using System.Text.RegularExpressions;
using Amber.Domain.Common;

namespace Amber.Domain.Blobs.ValueObjects;

/// <summary>
/// The SHA-256 of a blob's content as 64 lowercase hex characters. The client computes it, and it
/// names the blob in the API, so a device can reference a file before it's uploaded. The server
/// doesn't verify it: a wrong hash only mislabels the user's own file, which the client detects on
/// download.
/// </summary>
public partial class BlobHash : ValueObject
{
    public const int Length = 64;

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex BlobHashValidationRegex();

    public string Value { get; init; } = null!;

    // Private parameterless constructor for EF Core
    private BlobHash() { }

    public BlobHash(string value)
    {
        value = value.Trim().ToLowerInvariant();

        if (!BlobHashValidationRegex().IsMatch(value))
        {
            throw new InvalidOperationException(
                "The blob hash must be a SHA-256 written as 64 hex characters."
            );
        }

        Value = value;
    }

    public override string ToString() => Value;

    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Value;
    }
}
