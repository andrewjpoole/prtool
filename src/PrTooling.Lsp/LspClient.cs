using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;

namespace PrTooling.Lsp;

/// <summary>A range in a document, in LSP units (0-based line, UTF-16 column).</summary>
public sealed record LspLocation(string Uri, int StartLine, int StartCharacter, int EndLine, int EndCharacter);

/// <summary>A symbol from documentSymbol (flattened; <see cref="Container"/> is the parent's name or null).</summary>
public sealed record LspSymbol(string Name, int Kind, int StartLine, int StartCharacter, int EndLine, int EndCharacter, string? Container);

/// <summary>A caller from incoming calls: the calling symbol and where it is.</summary>
public sealed record LspCaller(string Name, int Kind, string Uri, int Line, int Character);

/// <summary>What the server said it can do. Only what prtool uses.</summary>
public sealed record LspCapabilities(bool Definition, bool References, bool Implementation, bool CallHierarchy, bool DocumentSymbol);

/// <summary>A known-answer query for <see cref="LspClient.ProbeReadyAsync"/>: the definition at this position must include a file with this name.</summary>
public sealed record LspProbe(string Uri, int Line, int Character, string ExpectedFileName);

/// <summary>Client limits.</summary>
public sealed record LspClientOptions
{
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan InitializeTimeout { get; init; } = TimeSpan.FromSeconds(120);

    public int MaxMessageBytes { get; init; } = LspTransport.DefaultMaxMessageBytes;

    /// <summary>Requests in flight at once; the rest wait.</summary>
    public int MaxInFlight { get; init; } = 4;

    /// <summary>Results kept per query (the rest are dropped).</summary>
    public int MaxResults { get; init; } = 500;
}

/// <summary>
/// A JSON-RPC 2.0 client for one language server over stdio (docs/design/lsp.md). One reader loop, a pending table, per-request timeout and cancellation
/// (<c>$/cancelRequest</c>). Requests are read-only queries: the client never sends edits. Server-to-client requests get minimal answers
/// (<c>workspace/configuration</c> nulls, capability registration and progress creation null) and anything else MethodNotFound. Every server string is untrusted.
/// </summary>
public sealed class LspClient : IDisposable
{
    private readonly LspTransport _transport;
    private readonly LspClientOptions _options;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly SemaphoreSlim _inFlight;
    private readonly CancellationTokenSource _stop = new();
    private long _nextId;
    private Task? _reader;
    private volatile string? _exitReason;
    private volatile bool _projectsInitialized;

    public LspClient(Stream serverOutput, Stream serverInput, LspClientOptions? options = null)
    {
        _options = options ?? new LspClientOptions();
        _transport = new LspTransport(serverOutput, serverInput, _options.MaxMessageBytes);
        _inFlight = new SemaphoreSlim(_options.MaxInFlight, _options.MaxInFlight);
    }

    /// <summary>Completes when the server's output ended, cleanly or not.</summary>
    public Task Completion => _reader ?? Task.CompletedTask;

    /// <summary>Why the connection ended (an exit, a protocol error); null while it is open.</summary>
    public string? ExitReason => _exitReason;

    public LspCapabilities? Capabilities { get; private set; }

    /// <summary>True after <c>workspace/projectInitializationComplete</c> (Roslyn LS only). Other servers never send it.</summary>
    public bool ProjectsInitialized => _projectsInitialized;

    public void Start() => _reader = Task.Run(ReadLoopAsync);

    public async Task<LspCapabilities> InitializeAsync(string rootUri, CancellationToken cancellationToken)
    {
        var parameters = new JsonObject
        {
            ["processId"] = Environment.ProcessId,
            ["rootUri"] = rootUri,
            ["workspaceFolders"] = new JsonArray(new JsonObject { ["uri"] = rootUri, ["name"] = "workspace" }),
            ["capabilities"] = new JsonObject
            {
                ["general"] = new JsonObject { ["positionEncodings"] = new JsonArray("utf-16") },
                ["workspace"] = new JsonObject { ["configuration"] = true, ["workspaceFolders"] = true },
                ["textDocument"] = new JsonObject
                {
                    ["definition"] = new JsonObject { ["linkSupport"] = true },
                    ["references"] = new JsonObject(),
                    ["implementation"] = new JsonObject { ["linkSupport"] = true },
                    ["callHierarchy"] = new JsonObject(),
                    ["documentSymbol"] = new JsonObject { ["hierarchicalDocumentSymbolSupport"] = true },
                },
                ["window"] = new JsonObject { ["workDoneProgress"] = true },
            },
        };
        JsonNode? result = await RequestAsync("initialize", parameters, _options.InitializeTimeout, cancellationToken).ConfigureAwait(false);
        JsonNode? caps = result?["capabilities"];
        Capabilities = new LspCapabilities(Has(caps, "definitionProvider"), Has(caps, "referencesProvider"), Has(caps, "implementationProvider"), Has(caps, "callHierarchyProvider"), Has(caps, "documentSymbolProvider"));
        await NotifyAsync("initialized", new JsonObject(), cancellationToken).ConfigureAwait(false);
        return Capabilities;
    }

    public Task DidOpenAsync(string uri, string languageId, string text, CancellationToken cancellationToken) =>
        NotifyAsync("textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = languageId, ["version"] = 1, ["text"] = text } }, cancellationToken);

    public async Task<IReadOnlyList<LspLocation>> DefinitionAsync(string uri, int line, int character, CancellationToken cancellationToken) =>
        Locations(await RequestAsync("textDocument/definition", Position(uri, line, character), null, cancellationToken).ConfigureAwait(false));

    public async Task<IReadOnlyList<LspLocation>> ImplementationAsync(string uri, int line, int character, CancellationToken cancellationToken) =>
        Locations(await RequestAsync("textDocument/implementation", Position(uri, line, character), null, cancellationToken).ConfigureAwait(false));

    public async Task<IReadOnlyList<LspLocation>> ReferencesAsync(string uri, int line, int character, CancellationToken cancellationToken)
    {
        JsonObject p = Position(uri, line, character);
        p["context"] = new JsonObject { ["includeDeclaration"] = false };
        return Locations(await RequestAsync("textDocument/references", p, null, cancellationToken).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<LspSymbol>> DocumentSymbolsAsync(string uri, CancellationToken cancellationToken)
    {
        JsonNode? result = await RequestAsync("textDocument/documentSymbol", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } }, null, cancellationToken).ConfigureAwait(false);
        var list = new List<LspSymbol>();
        Flatten(result as JsonArray, null, list);
        return list;
    }

    /// <summary>Callers of the symbol at a position. Throws <see cref="LspUnsupportedException"/> when the server has no call hierarchy (Roslyn LS): use references instead.</summary>
    public async Task<IReadOnlyList<LspCaller>> IncomingCallsAsync(string uri, int line, int character, CancellationToken cancellationToken)
    {
        if (Capabilities?.CallHierarchy != true)
        {
            throw new LspUnsupportedException("The server does not support call hierarchy.");
        }

        JsonNode? items = await RequestAsync("textDocument/prepareCallHierarchy", Position(uri, line, character), null, cancellationToken).ConfigureAwait(false);
        var callers = new List<LspCaller>();
        if (items is JsonArray { Count: > 0 } array && array[0] is JsonObject item)
        {
            JsonNode? calls = await RequestAsync("callHierarchy/incomingCalls", new JsonObject { ["item"] = item.DeepClone() }, null, cancellationToken).ConfigureAwait(false);
            foreach (JsonNode? call in calls as JsonArray ?? [])
            {
                JsonNode? from = call?["from"];
                if (from?["name"]?.GetValue<string>() is { } name && from["uri"]?.GetValue<string>() is { } u && callers.Count < _options.MaxResults)
                {
                    callers.Add(new LspCaller(name, Int(from["kind"]), u, Int(from["selectionRange"]?["start"]?["line"]), Int(from["selectionRange"]?["start"]?["character"])));
                }
            }
        }

        return callers;
    }

    /// <summary>
    /// Readiness probe (the spike: servers answer empty, not an error, until loading finishes). Asks the same known-answer definition query every
    /// <paramref name="interval"/> until it returns the expected file or <paramref name="deadline"/> passes. Returns the time it took.
    /// </summary>
    public async Task<TimeSpan> ProbeReadyAsync(LspProbe probe, TimeSpan deadline, TimeSpan interval, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(probe);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                IReadOnlyList<LspLocation> found = await DefinitionAsync(probe.Uri, probe.Line, probe.Character, cancellationToken).ConfigureAwait(false);
                if (found.Any(l => string.Equals(Uri.UnescapeDataString(l.Uri).Split('/').Last(), probe.ExpectedFileName, StringComparison.Ordinal)))
                {
                    return System.Diagnostics.Stopwatch.GetElapsedTime(started);
                }
            }
            catch (Exception ex) when (ex is LspRequestException or LspTimeoutException)
            {
                // Not ready: a server may answer an error or be slow while it loads.
            }

            if (System.Diagnostics.Stopwatch.GetElapsedTime(started) >= deadline)
            {
                throw new LspTimeoutException("The language server did not give the expected answer before the deadline.");
            }

            await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ShutdownAsync(CancellationToken cancellationToken)
    {
        _ = await RequestAsync("shutdown", null, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
        await NotifyAsync("exit", null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<JsonNode?> RequestAsync(string method, JsonNode? parameters, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        ThrowIfExited();
        await _inFlight.WaitAsync(cancellationToken).ConfigureAwait(false);
        long id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;
        try
        {
            ThrowIfExited();
            var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
            if (parameters is not null)
            {
                message["params"] = parameters;
            }

            await _transport.WriteAsync(message, cancellationToken).ConfigureAwait(false);
            try
            {
                return await completion.Task.WaitAsync(timeout ?? _options.RequestTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                _ = _pending.TryRemove(id, out _);
                await CancelQuietlyAsync(id).ConfigureAwait(false);
                if (ex is TimeoutException)
                {
                    throw new LspTimeoutException(string.Create(CultureInfo.InvariantCulture, $"'{method}' did not answer in time."), ex);
                }

                throw;
            }
        }
        finally
        {
            _ = _pending.TryRemove(id, out _);
            _ = _inFlight.Release();
        }
    }

    public Task NotifyAsync(string method, JsonNode? parameters, CancellationToken cancellationToken)
    {
        ThrowIfExited();
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        return _transport.WriteAsync(message, cancellationToken);
    }

    public void Dispose()
    {
        _stop.Cancel();
        FailAll(new LspServerExitedException("The client was disposed."));
        _transport.Dispose();
        _inFlight.Dispose();
        _stop.Dispose();
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                JsonObject? message = await _transport.ReadAsync(_stop.Token).ConfigureAwait(false);
                if (message is null)
                {
                    Fail("The language server closed its output.");
                    return;
                }

                await HandleAsync(message).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            Fail("The client stopped reading.");
        }
        catch (Exception ex) when (ex is LspProtocolException or IOException or ObjectDisposedException)
        {
            Fail(ex is LspProtocolException ? "Protocol error: " + ex.Message : "The language server connection failed.");
        }
    }

    private async Task HandleAsync(JsonObject message)
    {
        string? method = message["method"] is JsonValue m && m.TryGetValue(out string? text) ? text : null;
        JsonNode? id = message["id"];
        if (method is not null && id is not null)
        {
            await AnswerServerRequestAsync(method, id, message["params"]).ConfigureAwait(false);
        }
        else if (method is not null)
        {
            if (method == "workspace/projectInitializationComplete")
            {
                _projectsInitialized = true;
            }
        }
        else if (id is JsonValue idValue && idValue.TryGetValue(out long key) && _pending.TryRemove(key, out TaskCompletionSource<JsonNode?>? waiter))
        {
            if (message["error"] is JsonObject error)
            {
                _ = waiter.TrySetException(new LspRequestException(Int(error["code"]), error["message"] is JsonValue ev && ev.TryGetValue(out string? em) ? em : "error"));
            }
            else
            {
                _ = waiter.TrySetResult(message["result"]?.DeepClone());
            }
        }
    }

    private async Task AnswerServerRequestAsync(string method, JsonNode id, JsonNode? parameters)
    {
        var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone() };
        switch (method)
        {
            case "workspace/configuration":
                var nulls = new JsonArray();
                foreach (JsonNode? _ in parameters?["items"] as JsonArray ?? [])
                {
                    nulls.Add(null);
                }

                reply["result"] = nulls;
                break;
            case "client/registerCapability" or "client/unregisterCapability" or "window/workDoneProgress/create":
                reply["result"] = null;
                break;
            default:
                reply["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found" };
                break;
        }

        await _transport.WriteAsync(reply, _stop.Token).ConfigureAwait(false);
    }

    private async Task CancelQuietlyAsync(long id)
    {
        try
        {
            await _transport.WriteAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "$/cancelRequest", ["params"] = new JsonObject { ["id"] = id } }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The server is gone; the reader reports it.
        }
    }

    private void Fail(string reason)
    {
        _exitReason ??= reason;
        FailAll(new LspServerExitedException(reason));
    }

    private void FailAll(Exception reason)
    {
        foreach (long key in _pending.Keys)
        {
            if (_pending.TryRemove(key, out TaskCompletionSource<JsonNode?>? waiter))
            {
                _ = waiter.TrySetException(reason);
            }
        }
    }

    private void ThrowIfExited()
    {
        if (_exitReason is { } reason)
        {
            throw new LspServerExitedException(reason);
        }
    }

    private static JsonObject Position(string uri, int line, int character) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = uri },
        ["position"] = new JsonObject { ["line"] = line, ["character"] = character },
    };

    private static bool Has(JsonNode? capabilities, string name) => capabilities?[name] is { } node && !(node is JsonValue v && v.TryGetValue(out bool b) && !b);

    private static int Int(JsonNode? node) => node is JsonValue v && v.TryGetValue(out int i) ? i : 0;

    private List<LspLocation> Locations(JsonNode? result)
    {
        var list = new List<LspLocation>();
        IEnumerable<JsonNode?> items = result switch
        {
            JsonArray array => array,
            JsonObject single => [single],
            _ => [],
        };
        foreach (JsonNode? item in items)
        {
            string? uri = item?["uri"]?.GetValue<string>() ?? item?["targetUri"]?.GetValue<string>();
            JsonNode? range = item?["range"] ?? item?["targetSelectionRange"] ?? item?["targetRange"];
            if (uri is not null && range is not null && list.Count < _options.MaxResults)
            {
                list.Add(new LspLocation(uri, Int(range["start"]?["line"]), Int(range["start"]?["character"]), Int(range["end"]?["line"]), Int(range["end"]?["character"])));
            }
        }

        return list;
    }

    private static void Flatten(JsonArray? symbols, string? container, List<LspSymbol> into)
    {
        foreach (JsonNode? s in symbols ?? [])
        {
            JsonNode? range = s?["range"] ?? s?["location"]?["range"];
            if (s?["name"]?.GetValue<string>() is { } name && range is not null)
            {
                into.Add(new LspSymbol(name, Int(s["kind"]), Int(range["start"]?["line"]), Int(range["start"]?["character"]), Int(range["end"]?["line"]), Int(range["end"]?["character"]), container ?? s["containerName"]?.GetValue<string>()));
                Flatten(s["children"] as JsonArray, name, into);
            }
        }
    }
}
