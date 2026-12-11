using System.Text;
using System.Text.Json;

namespace PrTooling.Llm.Tests;

/// <summary>WI-08: the Anthropic Messages wire format. The response parser fails closed (RA-3).</summary>
public sealed class AnthropicMessagesTests
{
    [Theory]
    [InlineData("https://gateway.example.net", "https://gateway.example.net/v1/messages")]
    [InlineData("https://gateway.example.net/", "https://gateway.example.net/v1/messages")]
    [InlineData("https://gateway.example.net/litellm", "https://gateway.example.net/litellm/v1/messages")]
    [InlineData("https://gateway.example.net/litellm/", "https://gateway.example.net/litellm/v1/messages")]
    [InlineData("https://gateway.example.net:8443/a/b", "https://gateway.example.net:8443/a/b/v1/messages")]
    public void The_endpoint_is_v1_messages_under_the_base_path(string baseUrl, string expected) =>
        Assert.Equal(new Uri(expected), AnthropicMessages.EndpointFor(new Uri(baseUrl)));

    [Fact]
    public void The_request_body_holds_exactly_the_model_limit_and_redacted_prompt()
    {
        const string Text = "Say \"hi\".\nThen stop.";
        byte[] body = AnthropicMessages.RequestBody(TestValues.Model, TestValues.Prompt(Text), 16);

        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement root = document.RootElement;
        Assert.Equal(["model", "max_tokens", "messages"], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal(TestValues.Model, root.GetProperty("model").GetString());
        Assert.Equal(16, root.GetProperty("max_tokens").GetInt32());
        JsonElement message = Assert.Single(root.GetProperty("messages").EnumerateArray());
        Assert.Equal(["role", "content"], message.EnumerateObject().Select(p => p.Name));
        Assert.Equal("user", message.GetProperty("role").GetString());
        Assert.Equal(Text, message.GetProperty("content").GetString());
    }

    [Fact]
    public void A_valid_response_is_parsed()
    {
        ParsedMessage message = AnthropicMessages.ParseResponse(Encoding.UTF8.GetBytes(TestValues.ValidResponse));

        Assert.Equal(TestValues.Model, message.Model);
        Assert.Equal("pong", message.Text);
        Assert.Equal(12, message.InputTokens);
        Assert.Equal(3, message.OutputTokens);
    }

    [Fact]
    public void Several_text_blocks_are_concatenated_and_an_empty_content_array_is_empty_text()
    {
        string two = TestValues.ValidResponse.Replace("""[{"type":"text","text":"pong"}]""", """[{"type":"text","text":"po"},{"type":"text","text":"ng"}]""", StringComparison.Ordinal);
        string none = TestValues.ValidResponse.Replace("""[{"type":"text","text":"pong"}]""", "[]", StringComparison.Ordinal);

        Assert.Equal("pong", AnthropicMessages.ParseResponse(Encoding.UTF8.GetBytes(two)).Text);
        Assert.Equal(string.Empty, AnthropicMessages.ParseResponse(Encoding.UTF8.GetBytes(none)).Text);
    }

    /// <summary>One row per parser rule (RA-2, RA-3). Each mutates only the named part of a valid response.</summary>
    public static TheoryData<string, string> MalformedBodies { get; } = new()
    {
        { "empty body", string.Empty },
        { "not JSON", "<html>bad gateway</html>" },
        { "JSON array", "[]" },
        { "JSON string", "\"message\"" },
        // Both orders: whichever occurrence a lenient reader picks, one row is valid apart from the duplicate.
        { "duplicate member, bad value second", Valid().Replace("\"type\":\"message\",", "\"type\":\"message\",\"type\":\"error\",", StringComparison.Ordinal) },
        { "duplicate member, bad value first", Valid().Replace("\"type\":\"message\",", "\"type\":\"error\",\"type\":\"message\",", StringComparison.Ordinal) },
        { "type missing", Valid().Replace("\"type\":\"message\",", string.Empty, StringComparison.Ordinal) },
        { "type is error", Valid().Replace("\"type\":\"message\"", "\"type\":\"error\"", StringComparison.Ordinal) },
        { "type has other case", Valid().Replace("\"type\":\"message\"", "\"type\":\"Message\"", StringComparison.Ordinal) },
        { "role is user", Valid().Replace("\"role\":\"assistant\"", "\"role\":\"user\"", StringComparison.Ordinal) },
        { "role has other case", Valid().Replace("\"role\":\"assistant\"", "\"role\":\"Assistant\"", StringComparison.Ordinal) },
        { "role missing",Valid().Replace("\"role\":\"assistant\",", string.Empty, StringComparison.Ordinal) },
        { "model missing", Valid().Replace("\"model\":\"model-under-test\",", string.Empty, StringComparison.Ordinal) },
        { "model is a number", Valid().Replace("\"model\":\"model-under-test\"", "\"model\":7", StringComparison.Ordinal) },
        { "model empty", Valid().Replace("\"model\":\"model-under-test\"", "\"model\":\"\"", StringComparison.Ordinal) },
        { "model has a space", Valid().Replace("\"model\":\"model-under-test\"", "\"model\":\"model x\"", StringComparison.Ordinal) },
        { "model has a control character", Valid().Replace("\"model\":\"model-under-test\"", "\"model\":\"model\\u001b[31m\"", StringComparison.Ordinal) },
        // RC-3: the model is printed and put on a span, so the upper bound (0x7E) needs its own rows: DEL
        // just above it, a C1 control (U+009B, CSI) and a bidi override (U+202E). JSON escapes keep the
        // source ASCII; the parser sees the decoded characters.
        { "model has DEL", Valid().Replace("\"model\":\"model-under-test\"", "\"model\":\"model\\u007f\"", StringComparison.Ordinal) },
        { "model has a C1 control", Valid().Replace("\"model\":\"model-under-test\"", "\"model\":\"model\\u009b31m\"", StringComparison.Ordinal) },
        { "model has a bidi override", Valid().Replace("\"model\":\"model-under-test\"", "\"model\":\"model\\u202etset\"", StringComparison.Ordinal) },
        { "model over 200 characters", Valid().Replace("\"model\":\"model-under-test\"", $"\"model\":\"{new string('m', 201)}\"", StringComparison.Ordinal) },
        { "content missing", Valid().Replace("\"content\":[{\"type\":\"text\",\"text\":\"pong\"}],", string.Empty, StringComparison.Ordinal) },
        { "content is a string", Valid().Replace("[{\"type\":\"text\",\"text\":\"pong\"}]", "\"pong\"", StringComparison.Ordinal) },
        { "block is not an object", Valid().Replace("[{\"type\":\"text\",\"text\":\"pong\"}]", "[\"pong\"]", StringComparison.Ordinal) },
        { "block type tool_use", Valid().Replace("{\"type\":\"text\",\"text\":\"pong\"}", "{\"type\":\"tool_use\",\"text\":\"pong\"}", StringComparison.Ordinal) },
        { "block type thinking after a text block", Valid().Replace("{\"type\":\"text\",\"text\":\"pong\"}", "{\"type\":\"text\",\"text\":\"pong\"},{\"type\":\"thinking\",\"thinking\":\"x\"}", StringComparison.Ordinal) },
        { "block type has other case", Valid().Replace("{\"type\":\"text\",\"text\":\"pong\"}", "{\"type\":\"Text\",\"text\":\"pong\"}", StringComparison.Ordinal) },
        { "block type missing",Valid().Replace("{\"type\":\"text\",\"text\":\"pong\"}", "{\"text\":\"pong\"}", StringComparison.Ordinal) },
        { "block text missing", Valid().Replace("{\"type\":\"text\",\"text\":\"pong\"}", "{\"type\":\"text\"}", StringComparison.Ordinal) },
        { "block text is a number", Valid().Replace("\"text\":\"pong\"", "\"text\":1", StringComparison.Ordinal) },
        { "usage missing", Valid().Replace(",\"usage\":{\"input_tokens\":12,\"output_tokens\":3}", string.Empty, StringComparison.Ordinal) },
        { "usage is an array", Valid().Replace("{\"input_tokens\":12,\"output_tokens\":3}", "[12,3]", StringComparison.Ordinal) },
        { "input_tokens missing", Valid().Replace("\"input_tokens\":12,", string.Empty, StringComparison.Ordinal) },
        { "output_tokens missing", Valid().Replace(",\"output_tokens\":3", string.Empty, StringComparison.Ordinal) },
        { "input_tokens negative", Valid().Replace("\"input_tokens\":12", "\"input_tokens\":-1", StringComparison.Ordinal) },
        { "output_tokens negative", Valid().Replace("\"output_tokens\":3", "\"output_tokens\":-1", StringComparison.Ordinal) },
        { "input_tokens fractional", Valid().Replace("\"input_tokens\":12", "\"input_tokens\":1.5", StringComparison.Ordinal) },
        { "output_tokens a string", Valid().Replace("\"output_tokens\":3", "\"output_tokens\":\"3\"", StringComparison.Ordinal) },
        { "nesting deeper than 16", Valid().Replace("\"stop_reason\":\"end_turn\"", "\"stop_reason\":" + new string('[', 20) + new string(']', 20), StringComparison.Ordinal) },
        // A2: the root object is level 1, so 16 nested arrays make 17 levels, one past the bound.
        { "nesting of exactly 17", Nested(16) },
    };

    /// <summary>A3: the model bound is inclusive; 200 characters is a model name.</summary>
    [Fact]
    public void A_model_of_exactly_200_characters_is_accepted()
    {
        string model = new('m', 200);
        string body = Valid().Replace("\"model\":\"model-under-test\"", $"\"model\":\"{model}\"", StringComparison.Ordinal);

        Assert.Equal(model, AnthropicMessages.ParseResponse(Encoding.UTF8.GetBytes(body)).Model);
    }

    /// <summary>A2: the other side of the depth bound; 16 levels (the root object and 15 arrays) are read.</summary>
    [Fact]
    public void Nesting_of_exactly_16_is_accepted() =>
        Assert.Equal("pong", AnthropicMessages.ParseResponse(Encoding.UTF8.GetBytes(Nested(15))).Text);

    private static string Nested(int arrays) =>
        Valid().Replace("\"stop_reason\":\"end_turn\"", "\"stop_reason\":" + new string('[', arrays) + new string(']', arrays), StringComparison.Ordinal);

    [Theory]
    [MemberData(nameof(MalformedBodies))]
    public void Malformed_responses_are_refused_without_quoting(string rule, string body)
    {
        _ = rule;

        LlmException ex = Assert.Throws<LlmException>(() => AnthropicMessages.ParseResponse(Encoding.UTF8.GetBytes(body)));

        Assert.Equal(LlmFailureKind.MalformedResponse, ex.Kind);
        Assert.DoesNotContain("pong", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("bad gateway", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_malformed_row_differs_from_a_valid_body()
    {
        // A Replace that silently matched nothing would turn a negative row into a positive one.
        Assert.All(MalformedBodies, row => Assert.NotEqual(Valid(), row.Data.Item2));
    }

    [Fact]
    public void Zero_tokens_are_accepted()
    {
        string zero = Valid().Replace("\"input_tokens\":12", "\"input_tokens\":0", StringComparison.Ordinal);

        Assert.Equal(0, AnthropicMessages.ParseResponse(Encoding.UTF8.GetBytes(zero)).InputTokens);
    }

    /// <summary>The valid response, minified, so row replacements match exactly.</summary>
    private static string Valid()
    {
        using JsonDocument document = JsonDocument.Parse(TestValues.ValidResponse);
        return JsonSerializer.Serialize(document.RootElement);
    }
}
