using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrTooling.Store.Projection;

/// <summary>
/// Positive projection of a GitHub REST response onto a fixed list of JSON paths
/// (snapshot-field-allowlist.md rules 1-3). Output objects are built by copying listed paths into a
/// new object; nothing is ever deleted from the source, so a field GitHub adds later cannot leak.
/// <list type="bullet">
/// <item>A listed path that is missing or <c>null</c> is written as <c>null</c> (rule 3).</item>
/// <item>A leaf must be a string, number, <c>true</c> or <c>false</c>. An object or array where a
/// leaf is listed is refused, because copying it would keep every field inside it (rule 2: a path
/// never selects all fields of an object).</item>
/// <item>A non-leaf step must be an object, or an array for a <c>[]</c> step; any other shape is
/// refused (fail closed, RA-3). Elements of a <c>[]</c> step with sub-paths must be objects.</item>
/// </list>
/// </summary>
internal sealed partial class FieldProjection
{
    private readonly Node _root;

    private FieldProjection(bool rootIsArray, IReadOnlyList<string> paths)
    {
        RootIsArray = rootIsArray;
        Paths = paths;
        _root = new Node(string.Empty, IsArray: false);
        foreach (string path in paths)
        {
            if (!PathGrammar().IsMatch(path))
            {
                throw new ArgumentException($"'{path}' is not an allowlist path.", nameof(paths));
            }

            Node current = _root;
            string[] steps = path.Split('.');
            for (int i = 0; i < steps.Length; i++)
            {
                bool isArray = steps[i].EndsWith("[]", StringComparison.Ordinal);
                string name = isArray ? steps[i][..^2] : steps[i];
                Node? child = current.Children.Find(c => c.Name == name);
                if (child is null)
                {
                    child = new Node(name, isArray);
                    current.Children.Add(child);
                }
                else if (child.IsArray != isArray || child.Children.Count == 0 || i == steps.Length - 1)
                {
                    throw new ArgumentException($"'{path}' conflicts with another listed path.", nameof(paths));
                }

                current = child;
            }
        }
    }

    /// <summary>True when the file's root is an array of objects.</summary>
    public bool RootIsArray { get; }

    /// <summary>The listed paths, in document order.</summary>
    public IReadOnlyList<string> Paths { get; }

    public static FieldProjection Object(IReadOnlyList<string> paths) => new(rootIsArray: false, paths);

    public static FieldProjection ArrayOfObjects(IReadOnlyList<string> paths) => new(rootIsArray: true, paths);

    /// <summary>
    /// Writes the projection of <paramref name="source"/>. <paramref name="replaceLeaf"/> may replace
    /// the string value at a top-level leaf path (used for the Bugbot-stripped <c>body</c> of pr.json).
    /// </summary>
    public void Write(Utf8JsonWriter writer, JsonElement source, string file, IReadOnlyDictionary<string, string?>? replaceLeaf = null)
    {
        if (RootIsArray)
        {
            if (source.ValueKind != JsonValueKind.Array)
            {
                throw Refused(file, "$", "the root is not an array");
            }

            writer.WriteStartArray();
            int index = 0;
            foreach (JsonElement element in source.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    throw Refused(file, $"$[{index}]", "an element is not an object");
                }

                WriteObject(writer, element, _root, file, $"$[{index}]", replaceLeaf: null);
                index++;
            }

            writer.WriteEndArray();
            return;
        }

        if (source.ValueKind != JsonValueKind.Object)
        {
            throw Refused(file, "$", "the root is not an object");
        }

        WriteObject(writer, source, _root, file, "$", replaceLeaf);
    }

    /// <summary>Projects one root array element (for files whose rows are chosen by the caller, such as commits).</summary>
    public void WriteArray(Utf8JsonWriter writer, IEnumerable<JsonElement> elements, string file)
    {
        if (!RootIsArray)
        {
            throw new InvalidOperationException($"{file} does not have an array root.");
        }

        writer.WriteStartArray();
        int index = 0;
        foreach (JsonElement element in elements)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw Refused(file, $"$[{index}]", "an element is not an object");
            }

            WriteObject(writer, element, _root, file, $"$[{index}]", replaceLeaf: null);
            index++;
        }

        writer.WriteEndArray();
    }

    private static void WriteObject(
        Utf8JsonWriter writer,
        JsonElement source,
        Node node,
        string file,
        string at,
        IReadOnlyDictionary<string, string?>? replaceLeaf)
    {
        writer.WriteStartObject();
        foreach (Node child in node.Children)
        {
            string childAt = at + "." + child.Name;
            writer.WritePropertyName(child.Name);
            if (replaceLeaf is not null && child.Children.Count == 0 && !child.IsArray && replaceLeaf.TryGetValue(child.Name, out string? replacement))
            {
                if (replacement is null)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    writer.WriteStringValue(replacement);
                }

                continue;
            }

            if (!source.TryGetProperty(child.Name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            {
                writer.WriteNullValue();
                continue;
            }

            WriteValue(writer, value, child, file, childAt);
        }

        writer.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter writer, JsonElement value, Node node, string file, string at)
    {
        if (node.IsArray)
        {
            if (value.ValueKind != JsonValueKind.Array)
            {
                throw Refused(file, at, "expected an array");
            }

            writer.WriteStartArray();
            int index = 0;
            foreach (JsonElement element in value.EnumerateArray())
            {
                string elementAt = $"{at}[{index}]";
                if (node.Children.Count == 0)
                {
                    WriteScalar(writer, element, file, elementAt);
                }
                else if (element.ValueKind == JsonValueKind.Object)
                {
                    WriteObject(writer, element, node, file, elementAt, replaceLeaf: null);
                }
                else
                {
                    throw Refused(file, elementAt, "expected an object");
                }

                index++;
            }

            writer.WriteEndArray();
            return;
        }

        if (node.Children.Count == 0)
        {
            WriteScalar(writer, value, file, at);
            return;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw Refused(file, at, "expected an object");
        }

        WriteObject(writer, value, node, file, at, replaceLeaf: null);
    }

    private static void WriteScalar(Utf8JsonWriter writer, JsonElement value, string file, string at)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
            case JsonValueKind.Null:
                value.WriteTo(writer);
                return;
            default:
                throw Refused(file, at, "a listed leaf holds an object or array, which would keep fields that are not listed");
        }
    }

    private static SnapshotException Refused(string file, string at, string reason) =>
        new($"refused: {file} {at}: {reason} (snapshot field allowlist).");

    // Property names, with "[]" as the only non-name step (allowlist rule 2).
    [GeneratedRegex(@"\A[a-z_]+(\[\])?(\.[a-z_]+(\[\])?)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PathGrammar();

    private sealed record Node(string Name, bool IsArray)
    {
        public List<Node> Children { get; } = [];
    }
}
