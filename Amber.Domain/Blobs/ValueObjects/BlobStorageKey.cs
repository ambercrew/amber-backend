using Amber.Domain.Common;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Domain.Blobs.ValueObjects;

/// <summary>
/// Where a blob is kept in object storage. Only made from the server's own ids, never from client
/// input, so a client can't reach another user's objects.
/// </summary>
public class BlobStorageKey : ValueObject
{
    private BlobStorageKey(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static BlobStorageKey For(UserId userId, BlobId id) => new($"{PrefixFor(userId)}{id}");

    /// <summary>Every object of the user's starts with this, so they can all be deleted at once.</summary>
    public static string PrefixFor(UserId userId) => $"u/{userId}/";

    public override string ToString() => Value;

    protected override IEnumerable<object> GetEqualityComponents()
    {
        yield return Value;
    }
}
