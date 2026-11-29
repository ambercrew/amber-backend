using System.Text.Json;
using System.Text.Json.Serialization;

namespace Amber.Domain.Common;

/// <summary>
/// A strongly-typed entity id, so ids of different entities can't be mixed up (passing a session
/// id where a user id is expected doesn't compile). It's stored, and sent over JSON, as the bare
/// <typeparamref name="TValue" />.
/// </summary>
public interface IEntityId<TSelf, TValue>
    where TSelf : struct, IEntityId<TSelf, TValue>
    where TValue : notnull
{
    TValue Value { get; }

    static abstract TSelf From(TValue value);
}

/// <summary>Serializes an <see cref="IEntityId{TSelf,TValue}" /> as its bare value.</summary>
public class EntityIdJsonConverter<TId, TValue> : JsonConverter<TId>
    where TId : struct, IEntityId<TId, TValue>
    where TValue : notnull
{
    public override TId Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    ) => TId.From(JsonSerializer.Deserialize<TValue>(ref reader, options)!);

    public override void Write(Utf8JsonWriter writer, TId value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.Value, options);
}
