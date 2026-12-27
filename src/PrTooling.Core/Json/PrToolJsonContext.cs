using System.Text.Json;
using System.Text.Json.Serialization;
using PrTooling.Core.Model;

namespace PrTooling.Core.Json;

/// <summary>
/// Source-generated System.Text.Json context for PrStory and ReviewState (ADR-0001 §5): camelCase,
/// string enums with the schema values, nulls omitted, unknown and duplicate properties rejected,
/// nullable annotations respected, no comments, trailing commas or quoted numbers. Use
/// <see cref="PrToolJson"/> to read and write documents; it adds the version check and the
/// canonical output format.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    AllowDuplicateProperties = false,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    NumberHandling = JsonNumberHandling.Strict,
    ReadCommentHandling = JsonCommentHandling.Disallow,
    AllowTrailingCommas = false,
    WriteIndented = true,
    IndentSize = 2,
    NewLine = "\n",
    Converters = [typeof(Rfc3339DateTimeOffsetConverter)])]
[JsonSerializable(typeof(PrStory))]
[JsonSerializable(typeof(ReviewState))]
[JsonSerializable(typeof(Tour))]
public sealed partial class PrToolJsonContext : JsonSerializerContext;
