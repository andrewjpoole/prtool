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

    /// <summary>
    /// Reads one <see cref="Tour"/> object with the same strictness as the story reader (no unknown or duplicate properties,
    /// exactly one of commentId, groupId or anchor per step). Shape rules the schema owns are the validator's job.
    /// </summary>
    public static Tour ReadTour(string json) =>
        JsonSerializer.Deserialize(json, PrToolJsonContext.Default.Tour)
            ?? throw new JsonException("A tour must be a JSON object, not null.");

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

    /// <summary>
    /// Removes one leading UTF-8 byte order mark (README §9.2 "Well-formed input"). Shared within
    /// Core: the reader, stage 1 and the validator's own JSON load all remove the BOM this way, and
    /// only once, so a second BOM is malformed.
    /// </summary>
    internal static ReadOnlySpan<byte> StripBom(ReadOnlySpan<byte> utf8Json) =>
        utf8Json.StartsWith("﻿"u8) ? utf8Json[3..] : utf8Json;

    /// <summary>
    /// README §9.2 stage 1 before strict deserialisation, through the stage-1 function the validator
    /// shares (<see cref="VersionStage"/>). A root with exactly one MAJOR.MINOR <c>schemaVersion</c>
    /// that this reader does not support is INV-VER-1. A root with two or more <c>schemaVersion</c>
    /// members, whatever their values, is INV-SCHEMA and never INV-VER-1. Anything else (malformed
    /// JSON, a missing, non-string or non-MAJOR.MINOR version) is left for the deserialiser and the
    /// post-read schemaVersion check to report.
    /// </summary>
    private static void CheckVersionFirst(ReadOnlySpan<byte> utf8Json)
    {
        RootVersion root = VersionStage.ScanRoot(utf8Json);
        if (root.IsUnsupported)
        {
            throw new SchemaVersionException(SchemaVersionPolicy.UnsupportedMessage(root.Value!));
        }

        if (root.IsAmbiguous)
        {
            throw new JsonException(AmbiguousVersionMessage);
        }
    }

    internal const string AmbiguousVersionMessage =
        "The root object has more than one schemaVersion member; a member name may appear only once (INV-SCHEMA).";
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
