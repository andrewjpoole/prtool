using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using PrTooling.Core.Json;
using PrTooling.Core.Validation.Schema;

namespace PrTooling.Core.Validation;

/// <summary>
/// README §9.2 stages 1 and 2, shared by both validators, then the typed read that stages 3 and 4 work on.
/// </summary>
internal static class DocumentStages
{
    public const string PrStorySchemaId = "urn:prtool:schema:prstory:1";
    public const string ReviewStateSchemaId = "urn:prtool:schema:reviewstate:1";

    internal const string PrStoryResource = "PrTooling.Core.Schemas.prstory.v1.schema.json";
    internal const string ReviewStateResource = "PrTooling.Core.Schemas.reviewstate.v1.schema.json";

    private static readonly Lazy<SchemaSet> LazySchemas = new(LoadEmbeddedSchemas, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The committed schemas, embedded at build time (WI-04 (d)). A load failure is a build defect and throws.</summary>
    public static SchemaSet Schemas => LazySchemas.Value;

    /// <summary>
    /// Runs stage 1 (INV-VER-1) and stage 2 (well-formed input, duplicate members, JSON Schema), then
    /// reads the document into its C# type. Returns the document, or null after adding the stage's
    /// violations. Never throws for any input.
    /// </summary>
    public static T? Load<T>(ReadOnlyMemory<byte> input, string schemaId, JsonTypeInfo<T> typeInfo, List<Violation> violations)
        where T : class
    {
        // Stage 1 (README §9.2): only a well-formed root object with exactly one MAJOR.MINOR
        // schemaVersion that this reader does not support. Everything else is silent here.
        ReadOnlySpan<byte> json = PrToolJson.StripBom(input.Span);
        RootVersion root = VersionStage.ScanRoot(json);
        if (root.IsUnsupported)
        {
            violations.Add(new Violation(ViolationCodes.Ver1, "/schemaVersion", SchemaVersionPolicy.UnsupportedMessage(root.Value!)));
            return null;
        }

        // Stage 2: malformed input (one INV-SCHEMA at ""), then the schema.
        if (!WellFormedJson.TryLoad(input, out JsonDocument? document, out string? error))
        {
            violations.Add(new Violation(ViolationCodes.Schema, string.Empty, error!));
            return null;
        }

        using (document)
        {
            // Shape, then the typed-value rules (README §9.2 stage 2), which apply to every well-formed
            // document whether or not the shape check passes; both are reported together.
            JsonElement root2 = document!.RootElement;
            IReadOnlyList<SchemaError> errors = Schemas.Evaluate(schemaId, root2);
            IReadOnlyList<SchemaError> typed = Schemas.EvaluateTypedValues(schemaId, root2);
            if (errors.Count > 0 || typed.Count > 0)
            {
                violations.AddRange(errors.Concat(typed).Select(e => new Violation(ViolationCodes.Schema, e.Pointer, e.Message)));
                return null;
            }
        }

        // The typed read. The typed-value rules above are the contract, so a document that reaches here
        // is one the C# types can hold, and this read is expected to succeed. If it ever fails, it still
        // fails closed as INV-SCHEMA, at the System.Text.Json path of the failing value. The only failure
        // without a path is one that is not about a value at all (no known input), reported at "".
        try
        {
            T? document2 = JsonSerializer.Deserialize(json, typeInfo);
            if (document2 is not null)
            {
                return document2;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException or NotSupportedException)
        {
            violations.Add(new Violation(
                ViolationCodes.Schema,
                ex is JsonException je ? PointerFromPath(je.Path) : string.Empty,
                "is valid against the schema and the typed-value rules but cannot be read by this tool."));
            return null;
        }

        violations.Add(new Violation(ViolationCodes.Schema, string.Empty, "must be a JSON object."));
        return null;
    }

    /// <summary>Line count of README §2: the number of LF bytes, plus 1 if the content is non-empty and does not end with LF.</summary>
    public static long LineCount(byte[] content)
    {
        ReadOnlySpan<byte> span = content;
        long count = span.Count((byte)'\n');
        return span.Length > 0 && span[^1] != (byte)'\n' ? count + 1 : count;
    }

    /// <summary>
    /// Converts a System.Text.Json path (<c>$.changes[0].anchor['startLine']</c>) to an RFC 6901 pointer.
    /// Only schema-declared names reach this path (the schema already passed), so nothing from the
    /// document's free text appears. Anything unexpected gives <c>""</c>.
    /// </summary>
    internal static string PointerFromPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '$')
        {
            return string.Empty;
        }

        var pointer = new StringBuilder();
        int i = 1;
        while (i < path.Length)
        {
            if (path[i] == '.')
            {
                int end = i + 1;
                while (end < path.Length && path[end] != '.' && path[end] != '[')
                {
                    end++;
                }

                pointer.Append('/').Append(SchemaSet.Escape(path[(i + 1)..end]));
                i = end;
            }
            else if (path[i] == '[' && i + 1 < path.Length && path[i + 1] == '\'')
            {
                int end = path.IndexOf("']", i + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    return string.Empty;
                }

                pointer.Append('/').Append(SchemaSet.Escape(path[(i + 2)..end]));
                i = end + 2;
            }
            else if (path[i] == '[')
            {
                int end = path.IndexOf(']', i);
                if (end < 0 || !int.TryParse(path.AsSpan(i + 1, end - i - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                {
                    return string.Empty;
                }

                pointer.Append('/').Append(index.ToString(CultureInfo.InvariantCulture));
                i = end + 1;
            }
            else
            {
                return string.Empty;
            }
        }

        return pointer.ToString();
    }

    private static SchemaSet LoadEmbeddedSchemas() =>
        SchemaSet.Load([ReadResource(PrStoryResource), ReadResource(ReviewStateResource)]);

    internal static string ReadResource(string name)
    {
        using Stream stream = typeof(DocumentStages).Assembly.GetManifestResourceStream(name)
            ?? throw new SchemaLoadException($"The embedded schema {name} is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
