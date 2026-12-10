using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using PrTooling.Core.Model;

namespace PrTooling.Core.Json;

/// <summary>
/// Reads and writes PrStory and ReviewState documents.
/// <list type="bullet">
/// <item>Reading checks INV-VER-1 first, so a newer document gets an "upgrade the tool" error rather
/// than an unknown-property error, then deserialises strictly through <see cref="PrToolJsonContext"/>.
/// A leading UTF-8 byte order mark is ignored.</item>
/// <item>Writing is canonical: properties in schema order, nulls omitted, 2-space indent, LF line
/// endings, UTF-8 without a byte order mark, a final LF, and relaxed escaping: quote, backslash and
/// control characters are escaped; HTML-sensitive characters and BMP text are written literally;
/// supplementary-plane characters are written as <c>\uXXXX</c> surrogate pairs (System.Text.Json's
/// fixed behaviour).</item>
/// </list>
/// Reading does not run the JSON Schema or the INV-* invariants; that is the validator's job.
/// </summary>
public static class PrToolJson
{
    private static readonly JsonWriterOptions CanonicalWriterOptions = new()
    {
        Indented = true,
        IndentSize = 2,
        IndentCharacter = ' ',
        NewLine = "\n",

        // Documents are data files, never embedded raw in HTML or script, so HTML-sensitive
        // characters and BMP text are written as-is rather than as \uXXXX escapes. Viewers sanitise
        // markdown before rendering it (threat model, viewer rules).
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static PrStory ReadPrStory(ReadOnlySpan<byte> utf8Json) =>
        Read(utf8Json, PrToolJsonContext.Default.PrStory, s => s.SchemaVersion);

    public static PrStory ReadPrStory(string json) => ReadPrStory(Encoding.UTF8.GetBytes(json));

    public static ReviewState ReadReviewState(ReadOnlySpan<byte> utf8Json) =>
        Read(utf8Json, PrToolJsonContext.Default.ReviewState, s => s.SchemaVersion);

    public static ReviewState ReadReviewState(string json) => ReadReviewState(Encoding.UTF8.GetBytes(json));

    /// <summary>The canonical UTF-8 bytes of <paramref name="story"/>.</summary>
    public static byte[] WriteCanonical(PrStory story) => Write(story, PrToolJsonContext.Default.PrStory);

    /// <summary>The canonical UTF-8 bytes of <paramref name="state"/>.</summary>
    public static byte[] WriteCanonical(ReviewState state) => Write(state, PrToolJsonContext.Default.ReviewState);

    private static T Read<T>(ReadOnlySpan<byte> utf8Json, JsonTypeInfo<T> typeInfo, Func<T, string> version)
        where T : class
    {
        utf8Json = StripBom(utf8Json);
        CheckVersionFirst(utf8Json);

        T document = JsonSerializer.Deserialize(utf8Json, typeInfo)
            ?? throw new JsonException($"A {typeof(T).Name} document must be a JSON object, not null.");

        string schemaVersion = version(document);
        switch (SchemaVersionPolicy.Classify(schemaVersion))
        {
            case SchemaVersionStatus.Supported:
                break;
            case SchemaVersionStatus.Unsupported:
                throw new SchemaVersionException(SchemaVersionPolicy.UnsupportedMessage(schemaVersion));
            default:
                throw new JsonException(SchemaVersionPolicy.InvalidMessage);
        }

        return document;
    }

    private static byte[] Write<T>(T value, JsonTypeInfo<T> typeInfo)
    {
        ArgumentNullException.ThrowIfNull(value);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, CanonicalWriterOptions))
        {
            JsonSerializer.Serialize(writer, value, typeInfo);
        }

        buffer.Write("\n"u8);
        return buffer.WrittenSpan.ToArray();
    }

    private static ReadOnlySpan<byte> StripBom(ReadOnlySpan<byte> utf8Json) =>
        utf8Json.StartsWith("﻿"u8) ? utf8Json[3..] : utf8Json;

    /// <summary>
    /// Finds a top-level string <c>schemaVersion</c> and applies INV-VER-1 (README §9.2 stage 1) before
    /// strict deserialisation. Anything else (malformed JSON, a missing, non-string or non-MAJOR.MINOR
    /// version) is left for the deserialiser and the post-read schemaVersion check to report.
    /// </summary>
    private static void CheckVersionFirst(ReadOnlySpan<byte> utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool isVersion = reader.ValueTextEquals("schemaVersion"u8);
                if (!reader.Read())
                {
                    return;
                }

                if (isVersion)
                {
                    // Stage 1 speaks only for MAJOR.MINOR-shaped strings that are too new or not
                    // major 1. Everything else is a schema error, reported after deserialisation.
                    if (reader.TokenType == JsonTokenType.String &&
                        reader.GetString() is { } schemaVersion &&
                        SchemaVersionPolicy.Classify(schemaVersion) == SchemaVersionStatus.Unsupported)
                    {
                        throw new SchemaVersionException(SchemaVersionPolicy.UnsupportedMessage(schemaVersion));
                    }

                    return;
                }

                if (!reader.TrySkip())
                {
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is (JsonException and not SchemaVersionException) or InvalidOperationException)
        {
            // Malformed JSON or invalid UTF-8: the deserialiser reports it with a path.
        }
    }
}

/// <summary>
/// The document's <c>schemaVersion</c> fails INV-VER-1. Derives from <see cref="JsonException"/> so
/// callers that handle unreadable documents handle this too; <see cref="Code"/> tells them apart.
/// </summary>
public sealed class SchemaVersionException : JsonException
{
    public SchemaVersionException()
    {
    }

    public SchemaVersionException(string message)
        : base(message)
    {
    }

    public SchemaVersionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public string Code { get; } = SchemaVersionPolicy.Code;
}
