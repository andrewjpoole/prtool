using System.Buffers;
using System.Text;
using System.Text.Json;
using PrTooling.Redaction;

namespace PrTooling.Llm;

/// <summary>
/// The Anthropic Messages wire format (<c>POST {base}/v1/messages</c>), the format Claude Code itself
/// sends to <c>ANTHROPIC_BASE_URL</c> (ADR-0001 §5; WI-08 (d) records the user's confirmation for
/// the gateway). Prompt content enters only as <see cref="RedactedText"/>.
/// </summary>
internal static class AnthropicMessages
{
    public const string Path = "v1/messages";
    public const string VersionHeader = "anthropic-version";
    public const string Version = "2023-06-01";

    /// <summary>The endpoint under the base URL; a base path is kept (a trailing '/' is not doubled).</summary>
    public static Uri EndpointFor(Uri baseUri)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        var builder = new UriBuilder(baseUri) { Path = baseUri.AbsolutePath.TrimEnd('/') + "/" + Path };
        return builder.Uri;
    }

    /// <summary>The JSON body: one user message holding exactly the redacted text.</summary>
    public static byte[] RequestBody(string model, RedactedText prompt, int maxOutputTokens)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", model);
            writer.WriteNumber("max_tokens", maxOutputTokens);
            writer.WriteStartArray("messages");
            writer.WriteStartObject();
            writer.WriteString("role", "user");
            writer.WriteString("content", prompt.Text);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Parses a 200 response body. Fails closed (RA-3): the body must be a JSON object with
    /// <c>type</c> "message", <c>role</c> "assistant", a string <c>model</c>, a <c>content</c> array
    /// whose every block is <c>{ "type": "text", "text": string }</c>, and <c>usage</c> with
    /// non-negative integer <c>input_tokens</c> and <c>output_tokens</c>. Anything else (other block
    /// types included) is a <see cref="LlmFailureKind.MalformedResponse"/>. The message never quotes the body.
    /// </summary>
    public static ParsedMessage ParseResponse(ReadOnlySpan<byte> body)
    {
        JsonDocument document;
        try
        {
            // Duplicate members are ambiguous (which 'type' wins?), so they are refused, not resolved.
            document = JsonDocument.Parse(body.ToArray(), new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
        }
        catch (JsonException)
        {
            throw Malformed("the body is not JSON");
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw Malformed("the body is not a JSON object");
            }

            if (StringMember(root, "type") != "message")
            {
                throw Malformed("'type' is not \"message\"");
            }

            if (StringMember(root, "role") != "assistant")
            {
                throw Malformed("'role' is not \"assistant\"");
            }

            string model = StringMember(root, "model") ?? throw Malformed("'model' is missing");
            if (model.Length is 0 or > LlmEnvironment.MaxModelLength || model.Any(c => c < 0x21 || c > 0x7E))
            {
                // It is printed and put on a span, so it must be a plain model name.
                throw Malformed("'model' is not a model name");
            }

            if (!root.TryGetProperty("content", out JsonElement content) || content.ValueKind != JsonValueKind.Array)
            {
                throw Malformed("'content' is not an array");
            }

            var text = new StringBuilder();
            foreach (JsonElement block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object || StringMember(block, "type") != "text")
                {
                    throw Malformed("a content block is not a text block");
                }

                text.Append(StringMember(block, "text") ?? throw Malformed("a text block has no 'text' string"));
            }

            if (!root.TryGetProperty("usage", out JsonElement usage) || usage.ValueKind != JsonValueKind.Object)
            {
                throw Malformed("'usage' is missing");
            }

            long input = TokenCount(usage, "input_tokens");
            long output = TokenCount(usage, "output_tokens");
            return new ParsedMessage(model, text.ToString(), input, output);
        }
    }

    private static string? StringMember(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long TokenCount(JsonElement usage, string name)
    {
        if (!usage.TryGetProperty(name, out JsonElement value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt64(out long count)
            || count < 0)
        {
            throw Malformed($"'usage.{name}' is not a non-negative integer");
        }

        return count;
    }

    private static LlmException Malformed(string reason) =>
        new(LlmFailureKind.MalformedResponse, $"error: the LLM gateway response is not a valid Anthropic Messages response ({reason}); nothing from it was used.");
}

/// <summary>A parsed Anthropic Messages response. A class, not a record, so it never prints the model output.</summary>
internal sealed class ParsedMessage(string model, string text, long inputTokens, long outputTokens)
{
    public string Model { get; } = model;

    public string Text { get; } = text;

    public long InputTokens { get; } = inputTokens;

    public long OutputTokens { get; } = outputTokens;
}
