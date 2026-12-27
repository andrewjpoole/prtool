using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using PrTooling.Core.Json;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Json;

/// <summary>
/// Keeps the C# records and the schema files in step: every schema object maps to one record whose
/// JSON property names are the schema's, in the schema's order (which is the canonical write
/// order), with the same required set; every schema enum maps to one C# enum with the same values.
/// </summary>
public sealed class SchemaConformanceTests
{
    private static readonly (string File, string Pointer, Type Type)[] Objects =
    [
        ("prstory.v1.schema.json", "", typeof(PrStory)),
        ("prstory.v1.schema.json", "/$defs/prRef", typeof(PrRef)),
        ("prstory.v1.schema.json", "/$defs/anchor", typeof(Anchor)),
        ("prstory.v1.schema.json", "/$defs/anchorSource", typeof(AnchorSource)),
        ("prstory.v1.schema.json", "/$defs/lineRange", typeof(LineRange)),
        ("prstory.v1.schema.json", "/$defs/change", typeof(Change)),
        ("prstory.v1.schema.json", "/$defs/group", typeof(Group)),
        ("prstory.v1.schema.json", "/$defs/actor", typeof(Actor)),
        ("prstory.v1.schema.json", "/$defs/comment", typeof(Comment)),
        ("prstory.v1.schema.json", "/$defs/tour", typeof(Tour)),
        ("prstory.v1.schema.json", "/$defs/producer", typeof(Producer)),
        ("reviewstate.v1.schema.json", "", typeof(ReviewState)),
        ("reviewstate.v1.schema.json", "/$defs/fileIntervals", typeof(FileIntervals)),
        ("reviewstate.v1.schema.json", "/$defs/interval", typeof(Interval)),
    ];

    public static TheoryData<string, string, Type> ObjectDefinitions
    {
        get
        {
            var data = new TheoryData<string, string, Type>();
            foreach ((string file, string jsonPointer, Type type) in Objects)
            {
                data.Add(file, jsonPointer, type);
            }

            return data;
        }
    }

    public static TheoryData<string, Type> EnumDefinitions { get; } = new()
    {
        { "/$defs/side", typeof(Side) },
        { "/$defs/changeKind", typeof(ChangeKind) },
        { "/$defs/changeClass", typeof(ChangeClass) },
        { "/$defs/actor/properties/kind", typeof(ActorKind) },
        { "/$defs/producer/properties/kind", typeof(ProducerKind) },
    };

    [Theory]
    [MemberData(nameof(ObjectDefinitions))]
    public void Record_properties_match_the_schema_in_name_order_and_requiredness(string schemaFile, string jsonPointer, Type type)
    {
        JsonObject definition = Definition(schemaFile, jsonPointer);
        string[] schemaNames = definition["properties"]!.AsObject().Select(p => p.Key).ToArray();
        string[] schemaRequired = definition["required"]!.AsArray().Select(n => n!.GetValue<string>()).Order(StringComparer.Ordinal).ToArray();

        JsonTypeInfo info = PrToolJsonContext.Default.GetTypeInfo(type)!;
        string[] names = info.Properties.Select(p => p.Name).ToArray();
        string[] required = info.Properties.Where(p => p.IsRequired).Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(schemaNames, names);
        Assert.Equal(schemaRequired, required);
        Assert.False(definition["additionalProperties"]!.GetValue<bool>(), "The schema object must be closed.");
    }

    [Fact]
    public void Tour_step_properties_match_the_three_schema_variants()
    {
        JsonArray variants = Definition("prstory.v1.schema.json", "/$defs/tourStep")["oneOf"]!.AsArray();
        string[][] schemaNames = variants.Select(v => v!["properties"]!.AsObject().Select(p => p.Key).ToArray()).ToArray();

        // Each variant is its own property, then the shared 1.2 properties.
        Assert.All(schemaNames, n => Assert.Equal(["depth", "note"], n[1..]));
        string[] expected = [.. schemaNames.Select(n => n[0]), "depth", "note"];
        string[] names = PrToolJsonContext.Default.GetTypeInfo(typeof(TourStep))!.Properties.Select(p => p.Name).ToArray();

        Assert.Equal(expected, names);
    }

    [Theory]
    [MemberData(nameof(EnumDefinitions))]
    public void Enum_values_match_the_schema(string jsonPointer, Type enumType)
    {
        string[] schemaValues = Definition("prstory.v1.schema.json", jsonPointer)["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();

        JsonTypeInfo info = PrToolJsonContext.Default.GetTypeInfo(enumType)!;
        string[] values = Enum.GetValues(enumType).Cast<object>()
            .Select(v => JsonSerializer.Deserialize<string>(JsonSerializer.SerializeToUtf8Bytes(v, info))!)
            .ToArray();

        Assert.Equal(schemaValues, values);
    }

    [Fact]
    public void Every_closed_object_in_the_schemas_is_mapped()
    {
        // Guards against a schema MINOR adding an object definition without a record.
        var mapped = Objects.Select(o => (o.File, o.Pointer)).ToHashSet();
        foreach (string file in new[] { "prstory.v1.schema.json", "reviewstate.v1.schema.json" })
        {
            foreach ((string name, JsonNode? def) in Schema(file)["$defs"]!.AsObject())
            {
                if (def!["type"]?.GetValue<string>() == "object" && name != "tourStep")
                {
                    Assert.Contains((file, "/$defs/" + name), mapped);
                }
            }
        }
    }

    private static JsonObject Schema(string file) => JsonNode.Parse(TestRepo.ReadSchemaBytes(file))!.AsObject();

    private static JsonObject Definition(string file, string jsonPointer)
    {
        JsonNode node = Schema(file);
        foreach (string token in jsonPointer.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node[token]!;
        }

        return node.AsObject();
    }
}
