using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PrTooling.Store.Json;

namespace PrTooling.Store.Tests;

/// <summary>
/// WI-06 acceptance (g) and the manifest content rules. Schema validation itself runs in the
/// consumer's engine (RA-4): the golden files under SchemaVectors/ are the writer's exact output
/// (checked byte for byte here) and are validated with ajv 8 in u and non-u modes, together with
/// the invalid vectors and the pattern vectors (see SchemaVectors/README.md). The .NET port of each
/// pattern runs on the same pattern vectors below. When the WI-04 Core evaluator lands, whichever
/// PR is second adds a test validating these golden files with it.
/// </summary>
public sealed class ManifestTests
{
    private const string UpdateVariable = "PRTOOL_UPDATE_SCHEMA_VECTORS";

    private static readonly string VectorDirectory = Path.Combine(RepoRoot.Path, "tests", "PrTooling.Store.Tests", "SchemaVectors");

    internal static readonly GitRecipe Recipe = new(["diff", "--no-ext-diff", "--no-textconv", "--no-color"], "2.47.1");

    private static JsonElement WriteManifest(SnapshotInput input, out string snapshot, TempDir temp)
    {
        snapshot = SnapshotWriter.Write(temp.Raw, input).SnapshotDirectory;
        return Synthetic.ReadJson(Path.Combine(snapshot, SnapshotLayout.Manifest));
    }

    [Fact]
    public void Gh_diff_source_is_written_with_no_reason_or_recipe()
    {
        using var temp = new TempDir();
        JsonElement source = WriteManifest(Synthetic.Input(), out _, temp).GetProperty("diffSource");
        Assert.Equal("{\"method\":\"gh-pr-diff\"}", JsonSerializer.Serialize(source));
    }

    [Fact]
    public void Git_diff_source_is_written_with_the_recipe_and_no_reason()
    {
        using var temp = new TempDir();
        JsonElement source = WriteManifest(Synthetic.Input(diffSource: DiffSource.Git(Recipe)), out _, temp).GetProperty("diffSource");
        Assert.Equal("git", source.GetProperty("method").GetString());
        Assert.False(source.TryGetProperty("reason", out _));
        Assert.Equal(["diff", "--no-ext-diff", "--no-textconv", "--no-color"], source.GetProperty("gitRecipe").GetProperty("arguments").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal("2.47.1", source.GetProperty("gitRecipe").GetProperty("gitVersion").GetString());
    }

    [Fact]
    public void BodyEditedAfterReview_is_written_as_null()
    {
        using var temp = new TempDir();
        JsonElement manifest = WriteManifest(Synthetic.Input(), out _, temp);
        Assert.True(manifest.TryGetProperty("bodyEditedAfterReview", out JsonElement value));
        Assert.Equal(JsonValueKind.Null, value.ValueKind);
    }

    [Fact]
    public void EmailsDropped_is_true()
    {
        using var temp = new TempDir();
        Assert.Equal(JsonValueKind.True, WriteManifest(Synthetic.Input(), out _, temp).GetProperty("emailsDropped").ValueKind);
    }

    [Fact]
    public void Header_values_are_written()
    {
        using var temp = new TempDir();
        JsonElement manifest = WriteManifest(Synthetic.Input(), out _, temp);
        Assert.Equal("1", manifest.GetProperty("snapshotFormatVersion").GetString());
        Assert.Equal("2026-12-09T12:00:00Z", manifest.GetProperty("fetchedAt").GetString());
        Assert.Equal("0.1.0", manifest.GetProperty("toolVersion").GetString());
        Assert.False(manifest.TryGetProperty("redactionPolicyVersion", out _), "no fetch-time scan in M0 (ADR-0002), so no policy version");
        Assert.Equal(Synthetic.BaseSha, manifest.GetProperty("prRef").GetProperty("baseSha").GetString());
        Assert.Equal(Synthetic.HeadSha, manifest.GetProperty("prRef").GetProperty("headSha").GetString());
    }

    [Fact]
    public void DiffSha256_is_over_the_stored_diff_bytes()
    {
        using var temp = new TempDir();
        JsonElement manifest = WriteManifest(Synthetic.Input(), out string snapshot, temp);
        string expected = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(snapshot, "author-visible", "diff.patch"))));
        Assert.Equal(expected, manifest.GetProperty("diffSha256").GetString());
    }

    [Fact]
    public void Files_list_every_stored_partition_file_with_its_partition_and_hash()
    {
        using var temp = new TempDir();
        JsonElement manifest = WriteManifest(Synthetic.Input(), out string snapshot, temp);
        var listed = manifest.GetProperty("files").EnumerateArray().ToDictionary(f => f.GetProperty("path").GetString()!, f => f, StringComparer.Ordinal);

        string[] onDisk = Directory.EnumerateFiles(snapshot, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(snapshot, f).Replace('\\', '/'))
            .Where(f => f is not SnapshotLayout.Manifest)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(onDisk, listed.Keys.ToArray());
        foreach ((string path, JsonElement entry) in listed)
        {
            Assert.Equal(path.Split('/')[0], entry.GetProperty("partition").GetString());
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(snapshot, path)))), entry.GetProperty("sha256").GetString());
        }
    }

    [Fact]
    public void Excluded_files_are_listed_with_side_and_reason()
    {
        using var temp = new TempDir();
        JsonElement excluded = WriteManifest(Synthetic.Input(), out _, temp).GetProperty("excludedFiles");
        JsonElement entry = Assert.Single(excluded.EnumerateArray());
        Assert.Equal("certs/client.pfx", entry.GetProperty("path").GetString());
        Assert.Equal("head", entry.GetProperty("side").GetString());
        Assert.Equal("key-material-extension", entry.GetProperty("reason").GetString());
    }

    public static TheoryData<DiffSource> InvalidDiffSources() =>
    [
        new DiffSource(DiffMethod.GhPrDiff, Recipe),
        new DiffSource(DiffMethod.Git),
        DiffSource.Git(Recipe with { Arguments = [] }),
        DiffSource.Git(Recipe with { Arguments = ["https://user:pw@github.com/o/r.git"] }),
        DiffSource.Git(Recipe with { Arguments = ["--no-color\n"] }),
        DiffSource.Git(Recipe with { Arguments = [new string('a', 201)] }),
        DiffSource.Git(Recipe with { GitVersion = "git version 2.47.1" }),
        new DiffSource((DiffMethod)7),
    ];

    [Theory]
    [MemberData(nameof(InvalidDiffSources))]
    public void An_invalid_diff_source_is_refused_before_anything_is_written(DiffSource source)
    {
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(diffSource: source)));
        Assert.False(Directory.Exists(temp.Raw));
    }

    [Fact]
    public void A_recipe_argument_of_200_code_points_in_400_UTF16_units_is_accepted()
    {
        // maxLength counts code points (RA-4).
        string astral = string.Concat(Enumerable.Repeat("\U0001F600", 200));
        using var temp = new TempDir();
        Assert.NotNull(SnapshotWriter.Write(temp.Raw, Synthetic.Input(diffSource: DiffSource.Git(Recipe with { Arguments = [astral] }))));
    }

    [Theory]
    [InlineData("0.1.0 beta")]
    [InlineData("dev@host")]
    public void An_invalid_tool_version_is_refused(string version)
    {
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input() with { ToolVersion = version }));
    }

    [Fact]
    public void Timestamps_are_written_in_UTC()
    {
        using var temp = new TempDir();
        JsonElement manifest = WriteManifest(Synthetic.Input() with { FetchedAt = new DateTimeOffset(2026, 12, 9, 13, 0, 0, TimeSpan.FromHours(1)) }, out _, temp);
        Assert.Equal("2026-12-09T12:00:00Z", manifest.GetProperty("fetchedAt").GetString());
    }

    public static TheoryData<string, string> GoldenCases() => new()
    {
        { "manifest-gh.valid.json", SnapshotLayout.Manifest },
        { "manifest-git.valid.json", SnapshotLayout.Manifest },
    };

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public void Golden_vectors_are_the_writers_exact_output(string vector, string file)
    {
        SnapshotInput input = vector switch
        {
            "manifest-git.valid.json" => Synthetic.Input(diffSource: DiffSource.Git(Recipe)),
            _ => Synthetic.Input(),
        };
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, input).SnapshotDirectory;
        byte[] written = File.ReadAllBytes(Path.Combine(snapshot, file));
        string golden = Path.Combine(VectorDirectory, vector);

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            File.WriteAllBytes(golden, written);
        }

        Assert.True(File.Exists(golden), $"missing {golden}; run with {UpdateVariable}=1 and re-run ajv");
        Assert.Equal(Encoding.UTF8.GetString(File.ReadAllBytes(golden)), Encoding.UTF8.GetString(written));
    }

    private static List<(string Rule, string Value, bool Valid)> LoadPatternVectors()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(VectorDirectory, "pattern-vectors.json")));
        return [.. document.RootElement.EnumerateArray().Select(v => (v.GetProperty("rule").GetString()!, VectorValue(v), v.GetProperty("valid").GetBoolean()))];
    }

    /// <summary>One row per schema rule; the test checks every vector of the rule and names each one that disagrees.</summary>
    public static TheoryData<string> PatternRules() => new(LoadPatternVectors().Select(v => v.Rule).Distinct(StringComparer.Ordinal));

    /// <summary>
    /// A vector's value: either "value", or "repeat" {prefix, unit, count} for long boundary values
    /// (prefix + unit repeated count times). Anything else is an error (fail closed). check-with-ajv.cjs
    /// builds the same string.
    /// </summary>
    internal static string VectorValue(JsonElement vector)
    {
        if (vector.TryGetProperty("value", out JsonElement value))
        {
            return value.GetString()!;
        }

        JsonElement repeat = vector.GetProperty("repeat");
        string unit = repeat.GetProperty("unit").GetString()!;
        int count = repeat.GetProperty("count").GetInt32();
        return repeat.GetProperty("prefix").GetString() + string.Concat(Enumerable.Repeat(unit, count));
    }

    [Theory]
    [MemberData(nameof(PatternRules))]
    public void The_dotnet_port_of_each_schema_pattern_agrees_with_the_vectors(string rule)
    {
        var vectors = LoadPatternVectors().Where(v => v.Rule == rule).ToList();
        Assert.NotEmpty(vectors);
        string[] disagreements =
        [
            .. vectors
                .Where(v => PortResult(rule, v.Value) != v.Valid)
                .Select(v => $"{JsonSerializer.Serialize(v.Value.Length > 80 ? v.Value[..80] + "...(" + v.Value.Length + " chars)" : v.Value)}: vector says valid={v.Valid}")
        ];
        Assert.True(disagreements.Length == 0, $"The .NET port of '{rule}' disagrees with {disagreements.Length} of {vectors.Count} vectors:\n{string.Join("\n", disagreements)}");
    }

    private static bool PortResult(string rule, string value) => rule switch
    {
        "owner" => ValueRules.Owner().IsMatch(value),
        "repo" => ValueRules.Repo().IsMatch(value) && value is not "." and not "..",
        "sha" => ValueRules.Sha().IsMatch(value),
        "sha256" => ValueRules.Sha256().IsMatch(value),
        "toolVersion" => ValueRules.ToolVersion().IsMatch(value),
        "reason" => ValueRules.Reason().IsMatch(value),
        "gitVersion" => ValueRules.GitVersion().IsMatch(value),
        "gitArgument" => ValueRules.IsGitArgument(value),
        "repoPath" => ValueRules.IsPath(value),
        "storedPath" => ValueRules.IsStoredPath(value),
        "timestamp" => ValueRules.Timestamp().IsMatch(value),
        _ => throw new InvalidOperationException($"unknown rule {rule}: add it to the map (fail closed)"),
    };

    [Theory]
    [InlineData("snapshot-manifest.v1.schema.json", "manifest-gh.valid.json")]
    [InlineData("snapshot-manifest.v1.schema.json", "manifest-git.valid.json")]
    public void Every_written_object_has_exactly_the_schema_properties_it_requires_or_allows(string schemaFile, string vector)
    {
        // A structural cross-check in .NET (property names only, following local $ref): every member
        // written is declared by the schema, and every required member is written.
        JsonElement schema = Synthetic.ReadJson(Path.Combine(RepoRoot.Path, "docs", "schema", schemaFile));
        JsonElement instance = Synthetic.ReadJson(Path.Combine(VectorDirectory, vector));
        CheckObject(schema, schema, instance, "$");
    }

    [Fact]
    public void The_new_schemas_use_only_the_closed_keyword_set()
    {
        // Design review c31282c6: the Core evaluator supports exactly these keywords.
        string[] supported =
        [
            "$schema", "$id", "title", "description", "type", "$ref", "$defs", "required", "properties",
            "additionalProperties", "pattern", "items", "minLength", "maxLength", "enum", "const", "minimum",
            "uniqueItems", "minItems", "if", "then", "anyOf", "oneOf", "allOf", "not", "dependentRequired", "format",
        ];
        foreach (string file in new[] { "snapshot-manifest.v1.schema.json" })
        {
            var used = new SortedSet<string>(StringComparer.Ordinal);
            CollectKeywords(Synthetic.ReadJson(Path.Combine(RepoRoot.Path, "docs", "schema", file)), used, inNameMap: false);
            Assert.Empty(used.Except(supported, StringComparer.Ordinal));
        }
    }

    private static void CollectKeywords(JsonElement schema, SortedSet<string> used, bool inNameMap)
    {
        if (schema.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in schema.EnumerateArray())
            {
                CollectKeywords(item, used, inNameMap: false);
            }

            return;
        }

        if (schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (JsonProperty p in schema.EnumerateObject())
        {
            if (inNameMap)
            {
                // Keys of properties/$defs are names, not keywords; their values are schemas.
                CollectKeywords(p.Value, used, inNameMap: false);
                continue;
            }

            used.Add(p.Name);
            if (p.Name is "enum" or "const" or "required" or "description" or "title" or "pattern")
            {
                continue;
            }

            CollectKeywords(p.Value, used, inNameMap: p.Name is "properties" or "$defs");
        }
    }

    private static void CheckObject(JsonElement root, JsonElement schema, JsonElement instance, string at)
    {
        schema = Resolve(root, schema);
        if (schema.TryGetProperty("anyOf", out JsonElement anyOf) && instance.ValueKind != JsonValueKind.Null)
        {
            foreach (JsonElement option in anyOf.EnumerateArray())
            {
                JsonElement resolved = Resolve(root, option);
                if (!resolved.TryGetProperty("type", out JsonElement t) || t.GetString() != "null")
                {
                    CheckObject(root, resolved, instance, at);
                }
            }

            return;
        }

        if (instance.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out JsonElement items))
        {
            foreach (JsonElement item in instance.EnumerateArray())
            {
                CheckObject(root, items, item, at + "[]");
            }

            return;
        }

        if (instance.ValueKind != JsonValueKind.Object || !schema.TryGetProperty("properties", out JsonElement properties))
        {
            return;
        }

        foreach (JsonProperty member in instance.EnumerateObject())
        {
            Assert.True(properties.TryGetProperty(member.Name, out JsonElement sub), $"{at}.{member.Name} is not declared by the schema");
            CheckObject(root, sub, member.Value, at + "." + member.Name);
        }

        if (schema.TryGetProperty("required", out JsonElement required))
        {
            foreach (JsonElement name in required.EnumerateArray())
            {
                Assert.True(instance.TryGetProperty(name.GetString()!, out _), $"{at}.{name.GetString()} is required by the schema");
            }
        }
    }

    private static JsonElement Resolve(JsonElement root, JsonElement schema)
    {
        while (schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("$ref", out JsonElement reference))
        {
            string pointer = reference.GetString()!;
            Assert.StartsWith("#/$defs/", pointer, StringComparison.Ordinal);
            schema = root.GetProperty("$defs").GetProperty(pointer["#/$defs/".Length..]);
        }

        return schema;
    }
}
