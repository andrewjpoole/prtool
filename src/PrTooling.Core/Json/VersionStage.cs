using System.Text.Json;
using System.Text.Unicode;

namespace PrTooling.Core.Json;

/// <summary>What one pass over the root object's members found (README §9.2 stage 1).</summary>
/// <param name="WellFormed">The whole document is one well-formed JSON object.</param>
/// <param name="Count">How many root members are named <c>schemaVersion</c>, at any spelling the JSON
/// reader unescapes to that name. Counted up to the point the scan stopped.</param>
/// <param name="Value">The string value of the last <c>schemaVersion</c> member seen, or null when it
/// was not a string or there was none. It names the document's version only when
/// <paramref name="WellFormed"/> holds and <paramref name="Count"/> is 1.</param>
internal readonly record struct RootVersion(bool WellFormed, int Count, string? Value)
{
    /// <summary>The root has two or more <c>schemaVersion</c> members: INV-SCHEMA, never INV-VER-1.</summary>
    public bool IsAmbiguous => Count >= 2;

    /// <summary>
    /// Stage 1 reports INV-VER-1 only for a well-formed root object with exactly one string
    /// <c>schemaVersion</c> of MAJOR.MINOR shape that this reader does not support. Every other case
    /// is silent and left to stage 2 (INV-SCHEMA): absent, non-string, not MAJOR.MINOR, ambiguous
    /// (two or more members, whatever their values) or malformed JSON.
    /// </summary>
    public bool IsUnsupported =>
        WellFormed && Count == 1 && SchemaVersionPolicy.Classify(Value) == SchemaVersionStatus.Unsupported;
}

/// <summary>
/// README §9.2 stage 1 (INV-VER-1), shared by the PrToolJson reader and the validator (WI-04), so
/// both read the version the same way. It reads every root member, so it can tell one
/// <c>schemaVersion</c> from several; a reader never picks a version from an ambiguous document.
/// </summary>
internal static class VersionStage
{
    /// <summary>
    /// Scans <paramref name="utf8Json"/>, which the caller has already passed through
    /// <see cref="PrToolJson.StripBom"/> once. Input that is not valid UTF-8 throughout, including the
    /// bytes inside strings and member names, is not well formed (README §9.2): the JSON reader
    /// checks only structure, so the whole span is checked first. Nesting deeper than 64 levels
    /// (root = level 1) is the reader's default <c>MaxDepth</c> and makes the input malformed too.
    /// </summary>
    public static RootVersion ScanRoot(ReadOnlySpan<byte> utf8Json)
    {
        if (!Utf8.IsValid(utf8Json))
        {
            return new RootVersion(false, 0, null);
        }

        var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow, MaxDepth = WellFormedJson.MaxDepth });
        int count = 0;
        string? value = null;
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return new RootVersion(false, 0, null);
            }

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    // The root closed. A single-value reader throws here on anything after it other
                    // than whitespace (a second value or stray text), which makes the document malformed.
                    _ = reader.Read();
                    return new RootVersion(true, count, value);
                }

                bool isVersion = reader.ValueTextEquals("schemaVersion"u8);
                if (!reader.Read())
                {
                    break;
                }

                if (isVersion)
                {
                    count++;
                    value = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }

                if (!reader.TrySkip())
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Malformed JSON or invalid UTF-8: not well formed. The deserialiser reports it with a path.
        }

        return new RootVersion(false, count, value);
    }
}
