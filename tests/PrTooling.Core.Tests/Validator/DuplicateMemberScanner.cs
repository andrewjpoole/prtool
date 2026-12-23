using System.Text;
using System.Text.Json;

namespace PrTooling.Core.Tests.Validator;

/// <summary>
/// One repeated member name: the RFC 6901 pointer of the object that holds it and the unescaped name, then for the
/// first and the repeated member whether the name was written with escapes and its value. A string value is its
/// unescaped text, any other scalar its raw JSON text, and an object or array value is null.
/// </summary>
internal readonly record struct DuplicateMember(
    string ObjectPointer,
    string Name,
    bool FirstNameEscaped,
    string? FirstValue,
    bool SecondNameEscaped,
    string? SecondValue);

/// <summary>
/// Test-side reference scan for duplicate member names (README §9.2) in raw corpus documents.
/// It reads the raw bytes, because JsonDocument and JsonNode keep one value per name and would hide the duplicate.
/// Names are compared after unescaping, so "schemaVersion" duplicates "schemaVersion". A name repeated more
/// than twice gives one entry per repeat, each paired with the first member.
/// </summary>
internal static class DuplicateMemberScanner
{
    public static IReadOnlyList<DuplicateMember> Scan(ReadOnlySpan<byte> json)
    {
        var found = new List<DuplicateMember>();
        var frames = new Stack<Frame>();
        PendingMember? pending = null;
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                    Complete(frames, ref pending, found, value: null);
                    frames.Push(new Frame(ChildPointer(frames, pending), reader.TokenType == JsonTokenType.StartObject));
                    pending = null;
                    break;
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    frames.Pop();
                    AdvanceArrayIndex(frames);
                    break;
                case JsonTokenType.PropertyName:
                    pending = new PendingMember(ReadString(ref reader), reader.ValueIsEscaped);
                    break;
                default:
                    string value = reader.TokenType == JsonTokenType.String
                        ? ReadString(ref reader)
                        : Encoding.UTF8.GetString(reader.ValueSpan);
                    Complete(frames, ref pending, found, value);
                    pending = null;
                    AdvanceArrayIndex(frames);
                    break;
            }
        }

        return found;
    }

    // README 9.2 stage 2: an unpaired surrogate escape is well formed but cannot be decoded, and GetString throws on
    // it. Fall back to the raw (still escaped) token text, so such a string compares by its spelling.
    private static string ReadString(ref Utf8JsonReader reader)
    {
        try
        {
            return reader.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return Encoding.UTF8.GetString(reader.ValueSpan);
        }
    }

    // Records the member whose name was just read, now that its value is known. The pending name stays set for an
    // object or array value, so ChildPointer can still use it.
    private static void Complete(Stack<Frame> frames, ref PendingMember? pending, List<DuplicateMember> found, string? value)
    {
        if (pending is not { } member)
        {
            return;
        }

        Frame frame = frames.Peek();
        if (frame.Members.TryGetValue(member.Name, out FirstMember first))
        {
            found.Add(new DuplicateMember(frame.Pointer, member.Name, first.NameEscaped, first.Value, member.NameEscaped, value));
        }
        else
        {
            frame.Members.Add(member.Name, new FirstMember(member.NameEscaped, value));
        }
    }

    private static void AdvanceArrayIndex(Stack<Frame> frames)
    {
        if (frames.Count > 0 && !frames.Peek().IsObject)
        {
            frames.Peek().Index++;
        }
    }

    private static string ChildPointer(Stack<Frame> frames, PendingMember? pending)
    {
        if (frames.Count == 0)
        {
            return string.Empty;
        }

        Frame parent = frames.Peek();
        string token = parent.IsObject
            ? pending!.Value.Name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)
            : parent.Index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return parent.Pointer + "/" + token;
    }

    private readonly record struct PendingMember(string Name, bool NameEscaped);

    private readonly record struct FirstMember(bool NameEscaped, string? Value);

    private sealed class Frame(string pointer, bool isObject)
    {
        public string Pointer { get; } = pointer;

        public bool IsObject { get; } = isObject;

        public Dictionary<string, FirstMember> Members { get; } = new(StringComparer.Ordinal);

        public int Index { get; set; }
    }
}
