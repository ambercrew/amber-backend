using System.Text.Json.Serialization;
using Amber.Domain.Common;

namespace Amber.Domain.Users.ValueObjects;

[JsonConverter(typeof(EntityIdJsonConverter<UserSessionId, Guid>))]
public readonly record struct UserSessionId(Guid Value) : IEntityId<UserSessionId, Guid>
{
    public static UserSessionId From(Guid value) => new(value);

    public static UserSessionId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString();
}
