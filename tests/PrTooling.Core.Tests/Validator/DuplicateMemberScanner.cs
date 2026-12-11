using System.Text.Json;

namespace PrTooling.Core.Tests.Validator;

/// <summary>One repeated member name: the RFC 6901 pointer of the object that holds it, and the unescaped name.</summary>
internal readonly record struct DuplicateMember(string ObjectPointer, string Name);

/// <summary>
/// Test-side reference scan for duplicate member names (README §9.2) in raw corpus documents.
/// It reads the raw bytes, because JsonDocument and JsonNode keep one value per name and would hide the duplicate.
/// Names are compared after unescaping, so "schemaVersion" duplicates "schemaVersion".
/// </summary>
internal static class DuplicateMemberScanner
{
    public static IReadOnlyList<DuplicateMember> Scan(ReadOnlySpan<byte> json)
    {
        var found = new List<DuplicateMember>();
        var frames = new Stack<Frame>();
        string? pendingName = null;
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow });

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                    frames.Push(new Frame(ChildPointer(frames, pendingName), reader.TokenType == JsonTokenType.StartObject));
                    pendingName = null;
                    break;
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    frames.Pop();
                    if (frames.Count > 0 && !frames.Peek().IsObject)
                    {
                        frames.Peek().Index++;
                    }

                    break;
                case JsonTokenType.PropertyName:
                    Frame frame = frames.Peek();
                    pendingName = reader.GetString()!;
                    if (!frame.Names.Add(pendingName))
                    {
                        found.Add(new DuplicateMember(frame.Pointer, pendingName));
                    }

                    break;
                default:
                    pendingName = null;
                    if (frames.Count > 0 && !frames.Peek().IsObject)
                    {
                        frames.Peek().Index++;
                    }

                    break;
            }
        }

        return found;
    }

    private static string ChildPointer(Stack<Frame> frames, string? name)
    {
        if (frames.Count == 0)
        {
            return string.Empty;
        }

        Frame parent = frames.Peek();
        string token = parent.IsObject
            ? name!.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)
            : parent.Index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return parent.Pointer + "/" + token;
    }

    private sealed class Frame(string pointer, bool isObject)
    {
        public string Pointer { get; } = pointer;

        public bool IsObject { get; } = isObject;

        public HashSet<string> Names { get; } = new(StringComparer.Ordinal);

        public int Index { get; set; }
    }
}
