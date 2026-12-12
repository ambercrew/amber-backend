using System.Text.Json.Serialization;
using Amber.Domain.Common;

namespace Amber.Domain.Blobs.ValueObjects;

[JsonConverter(typeof(EntityIdJsonConverter<BlobId, Guid>))]
public readonly record struct BlobId(Guid Value) : IEntityId<BlobId, Guid>
{
    public static BlobId From(Guid value) => new(value);

    public static BlobId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}
