using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

// Canned LSP server for tests. Options: --dump-env <file>, --ready-after-ms <n>, --call-hierarchy, --chunk.
string? dumpEnv = ValueOf("--dump-env");
int readyAfterMs = int.Parse(ValueOf("--ready-after-ms") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
bool callHierarchy = args.Contains("--call-hierarchy");
bool chunk = args.Contains("--chunk");
var clock = Stopwatch.StartNew();
Stream input = Console.OpenStandardInput();
Stream output = Console.OpenStandardOutput();
Console.Error.WriteLine("fake-server started \u0001with control char");

if (dumpEnv is not null)
{
    var env = new JsonObject();
    foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
    {
        env[(string)e.Key] = (string?)e.Value;
    }

    File.WriteAllText(dumpEnv, env.ToJsonString());
}

while (Read() is { } message)
{
    string? method = message["method"]?.GetValue<string>();
    JsonNode? id = message["id"]?.DeepClone();
    if (method is null || id is null)
    {
        if (method == "exit")
        {
            return 0;
        }

        continue;
    }

    JsonNode? uriNode = message["params"]?["textDocument"]?["uri"];
    switch (method)
    {
        case "initialize":
            Send(new JsonObject
            {
                ["id"] = id,
                ["result"] = new JsonObject
                {
                    ["capabilities"] = new JsonObject
                    {
                        ["definitionProvider"] = true,
                        ["referencesProvider"] = true,
                        ["implementationProvider"] = true,
                        ["documentSymbolProvider"] = true,
                        ["callHierarchyProvider"] = callHierarchy,
                    },
                },
            });
            break;
        case "textDocument/definition":
            Send(new JsonObject { ["id"] = id, ["result"] = clock.ElapsedMilliseconds < readyAfterMs ? null : new JsonArray(Loc("file:///fake/Target.cs")) });
            break;
        case "textDocument/references" or "textDocument/implementation":
            Send(new JsonObject { ["id"] = id, ["result"] = new JsonArray(Loc("file:///fake/A.cs"), Loc("file:///fake/B.cs")) });
            break;
        case "textDocument/documentSymbol":
            Send(new JsonObject
            {
                ["id"] = id,
                ["result"] = new JsonArray(new JsonObject
                {
                    ["name"] = "Outer",
                    ["kind"] = 5,
                    ["range"] = Range(),
                    ["selectionRange"] = Range(),
                    ["children"] = new JsonArray(new JsonObject { ["name"] = "Inner", ["kind"] = 6, ["range"] = Range(), ["selectionRange"] = Range() }),
                }),
            });
            break;
        case "textDocument/prepareCallHierarchy":
            Send(new JsonObject { ["id"] = id, ["result"] = new JsonArray(new JsonObject { ["name"] = "Target", ["kind"] = 6, ["uri"] = uriNode?.DeepClone(), ["range"] = Range(), ["selectionRange"] = Range() }) });
            break;
        case "callHierarchy/incomingCalls":
            Send(new JsonObject
            {
                ["id"] = id,
                ["result"] = new JsonArray(new JsonObject
                {
                    ["from"] = new JsonObject { ["name"] = "Caller", ["kind"] = 6, ["uri"] = "file:///fake/Caller.cs", ["range"] = Range(), ["selectionRange"] = Range(7, 3) },
                    ["fromRanges"] = new JsonArray(Range()),
                }),
            });
            break;
        case "test/serverRequest":
            Send(new JsonObject { ["id"] = 9001, ["method"] = "workspace/configuration", ["params"] = new JsonObject { ["items"] = new JsonArray(new JsonObject(), new JsonObject()) } });
            JsonObject configuration = ReadResponse(9001);
            Send(new JsonObject { ["id"] = 9002, ["method"] = "foo/unknown", ["params"] = new JsonObject() });
            JsonObject unknown = ReadResponse(9002);
            Send(new JsonObject { ["id"] = id, ["result"] = new JsonObject { ["configuration"] = configuration["result"]?.DeepClone(), ["unknownError"] = unknown["error"]?["code"]?.DeepClone() } });
            break;
        case "test/crash":
            return 3;
        case "test/hang":
            break;
        case "test/oversize":
            WriteRaw("Content-Length: 99999999\r\n\r\n");
            break;
        case "test/garbage":
            WriteRaw("Content-Length: abc\r\n\r\n");
            break;
        case "test/cancelled":
            Send(new JsonObject { ["id"] = id, ["result"] = "late" });
            break;
        case "shutdown":
            Send(new JsonObject { ["id"] = id, ["result"] = null });
            break;
        default:
            Send(new JsonObject { ["id"] = id, ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found" } });
            break;
    }
}

return 0;

string? ValueOf(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

static JsonObject Range(int line = 1, int character = 2) => new()
{
    ["start"] = new JsonObject { ["line"] = line, ["character"] = character },
    ["end"] = new JsonObject { ["line"] = line, ["character"] = character + 3 },
};

static JsonObject Loc(string uri) => new() { ["uri"] = uri, ["range"] = Range() };

JsonObject? Read()
{
    int length = -1;
    var header = new StringBuilder();
    while (true)
    {
        int b = input.ReadByte();
        if (b < 0)
        {
            return null;
        }

        header.Append((char)b);
        if (header.Length >= 4 && header.ToString(header.Length - 4, 4) == "\r\n\r\n")
        {
            break;
        }
    }

    foreach (string line in header.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
    {
        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
        {
            length = int.Parse(line[15..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    byte[] body = new byte[length];
    int read = 0;
    while (read < length)
    {
        int n = input.Read(body, read, length - read);
        if (n == 0)
        {
            return null;
        }

        read += n;
    }

    return JsonNode.Parse(body) as JsonObject;
}

JsonObject ReadResponse(int id)
{
    while (Read() is { } m)
    {
        if (m["id"]?.GetValue<int>() == id && m["method"] is null)
        {
            return m;
        }
    }

    return [];
}

void Send(JsonObject message)
{
    message["jsonrpc"] = "2.0";
    byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
    byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
    byte[] all = [.. header, .. body];
    if (chunk)
    {
        for (int i = 0; i < all.Length; i += 3)
        {
            output.Write(all, i, Math.Min(3, all.Length - i));
            output.Flush();
        }
    }
    else
    {
        output.Write(all);
        output.Flush();
    }
}

void WriteRaw(string text)
{
    output.Write(Encoding.ASCII.GetBytes(text));
    output.Flush();
}
