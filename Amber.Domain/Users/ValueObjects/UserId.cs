using System.Text.Json.Serialization;
using Amber.Domain.Common;

namespace Amber.Domain.Users.ValueObjects;

[JsonConverter(typeof(EntityIdJsonConverter<UserId, Guid>))]
public readonly record struct UserId(Guid Value) : IEntityId<UserId, Guid>
{
    public static UserId From(Guid value) => new(value);

    public static UserId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}
