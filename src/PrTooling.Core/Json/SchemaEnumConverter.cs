using System.Text.Json;
using System.Text.Json.Serialization;
using PrTooling.Core.Model;

namespace PrTooling.Core.Json;

/// <summary>
/// Strict string-enum converter with an explicit table of schema values. Unlike
/// <see cref="JsonStringEnumConverter"/>, it accepts no integers, no case variants and no
/// comma-separated lists: only the exact schema strings. Error messages never echo the
/// document's value.
/// </summary>
internal abstract class SchemaEnumConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    private readonly (TEnum Value, string Name)[] _values;

    protected SchemaEnumConverter(params (TEnum Value, string Name)[] values) => _values = values;

    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            foreach ((TEnum value, string name) in _values)
            {
                if (reader.ValueTextEquals(name))
                {
                    return value;
                }
            }
        }

        throw new JsonException($"Expected one of {AllowedList()} for {typeof(TEnum).Name}.");
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        foreach ((TEnum candidate, string name) in _values)
        {
            if (EqualityComparer<TEnum>.Default.Equals(candidate, value))
            {
                writer.WriteStringValue(name);
                return;
            }
        }

        throw new JsonException($"{typeof(TEnum).Name} value {value} has no schema name.");
    }

    private string AllowedList() => string.Join(", ", _values.Select(v => $"\"{v.Name}\""));
}

internal sealed class SideConverter() : SchemaEnumConverter<Side>(
    (Side.Base, "base"),
    (Side.Head, "head"));

internal sealed class ChangeKindConverter() : SchemaEnumConverter<ChangeKind>(
    (ChangeKind.Add, "add"),
    (ChangeKind.Delete, "delete"),
    (ChangeKind.Modify, "modify"),
    (ChangeKind.Move, "move"),
    (ChangeKind.Rename, "rename"));

internal sealed class ChangeClassConverter() : SchemaEnumConverter<ChangeClass>(
    (ChangeClass.Significant, "significant"),
    (ChangeClass.Supporting, "supporting"),
    (ChangeClass.Trivial, "trivial"));

internal sealed class ActorKindConverter() : SchemaEnumConverter<ActorKind>(
    (ActorKind.Human, "human"),
    (ActorKind.Agent, "agent"));

internal sealed class ProducerKindConverter() : SchemaEnumConverter<ProducerKind>(
    (ProducerKind.Author, "author"),
    (ProducerKind.RetroAuthor, "retroAuthor"),
    (ProducerKind.Tool, "tool"));
