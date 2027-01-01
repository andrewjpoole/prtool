using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace PrTooling.Lsp.Tests;

/// <summary>The client, session and environment against a canned server process (never a real language server, never the network).</summary>
public sealed class LspClientTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lsp-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<LspSession> _sessions = [];

    public LspClientTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (LspSession s in _sessions)
        {
            s.StopAsync().GetAwaiter().GetResult();
        }

        Directory.Delete(_root, recursive: true);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string DotnetRoot =>
        Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));

    private static LspServerDefinition Fake(params string[] arguments)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "PrTooling.Lsp.FakeServer.exe" : "PrTooling.Lsp.FakeServer");
        return new LspServerDefinition("fake", "fake", "1", exe, arguments, [], null, "n/a", Required: false);
    }

    private async Task<LspSession> StartAsync(LspServerDefinition definition, LspSessionOptions? options = null)
    {
        string session = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(session);
        IReadOnlyDictionary<string, string> environment = LspEnvironment.Build(session, "/usr/bin:/bin", DotnetRoot);
        LspSession started = await LspSession.StartAsync(definition, _root, session, environment, [], options ?? new LspSessionOptions { AllowUnpinned = true }, Ct);
        _sessions.Add(started);
        return started;
    }

    [Fact]
    public async Task Queries_round_trip_even_when_the_server_writes_three_bytes_at_a_time()
    {
        LspSession s = await StartAsync(Fake("--chunk", "--call-hierarchy"));

        Assert.True(s.Client.Capabilities!.CallHierarchy);
        Assert.Equal("Target.cs", Path.GetFileName((await s.Client.DefinitionAsync("file:///x/a.cs", 0, 0, Ct)).Single().Uri));
        Assert.Equal(2, (await s.Client.ReferencesAsync("file:///x/a.cs", 0, 0, Ct)).Count);
        Assert.Equal(2, (await s.Client.ImplementationAsync("file:///x/a.cs", 0, 0, Ct)).Count);
        Assert.Equal(["Outer", "Inner"], (await s.Client.DocumentSymbolsAsync("file:///x/a.cs", Ct)).Select(x => x.Name));
        LspCaller caller = (await s.Client.IncomingCallsAsync("file:///x/a.cs", 0, 0, Ct)).Single();
        Assert.Equal(("Caller", 7, 3), (caller.Name, caller.Line, caller.Character));
    }

    [Fact]
    public async Task Call_hierarchy_is_refused_when_the_server_does_not_advertise_it()
    {
        LspSession s = await StartAsync(Fake());

        _ = await Assert.ThrowsAsync<LspUnsupportedException>(() => s.Client.IncomingCallsAsync("file:///x/a.cs", 0, 0, Ct));
    }

    [Fact]
    public async Task Server_requests_get_minimal_answers_and_unknown_ones_method_not_found()
    {
        LspSession s = await StartAsync(Fake());

        JsonNode? result = await s.Client.RequestAsync("test/serverRequest", null, null, Ct);

        Assert.Equal(2, result!["configuration"]!.AsArray().Count);
        Assert.All(result["configuration"]!.AsArray(), n => Assert.Null(n));
        Assert.Equal(-32601, result["unknownError"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_timeout_cancels_the_request_and_the_session_keeps_working()
    {
        LspSession s = await StartAsync(Fake());

        _ = await Assert.ThrowsAsync<LspTimeoutException>(() => s.Client.RequestAsync("test/hang", null, TimeSpan.FromMilliseconds(300), Ct));

        Assert.Single(await s.Client.DefinitionAsync("file:///x/a.cs", 0, 0, Ct));
        Assert.Empty(s.Client.ExitReason ?? string.Empty);
    }

    [Theory]
    [InlineData("test/crash", "closed")]
    [InlineData("test/oversize", "Protocol")]
    [InlineData("test/garbage", "Protocol")]
    public async Task A_crash_or_a_bad_message_fails_pending_requests_and_the_session(string method, string reasonContains)
    {
        LspSession s = await StartAsync(Fake(), new LspSessionOptions { AllowUnpinned = true, Client = new LspClientOptions { MaxMessageBytes = 1024 * 1024 } });

        _ = await Assert.ThrowsAsync<LspServerExitedException>(() => s.Client.RequestAsync(method, null, TimeSpan.FromSeconds(20), Ct));

        Assert.Contains(reasonContains, s.Client.ExitReason, StringComparison.Ordinal);
        await WaitAsync(() => s.State == LspSessionState.Failed);
        _ = await Assert.ThrowsAsync<LspServerExitedException>(() => s.Client.DefinitionAsync("file:///x/a.cs", 0, 0, Ct));
        Assert.Contains(s.StderrTail, l => l == "fake-server started with control char");
    }

    [Fact]
    public async Task The_child_gets_a_built_environment_with_no_inherited_secrets()
    {
        string[] secrets = ["GH_TOKEN", "GITHUB_TOKEN", "AWS_SECRET_ACCESS_KEY", "AZURE_CLIENT_SECRET", "SSH_AUTH_SOCK", "NPM_TOKEN", "ANTHROPIC_API_KEY", "MY_SERVICE_PASSWORD"];
        foreach (string name in secrets)
        {
            Environment.SetEnvironmentVariable(name, "s3cret-value");
        }

        try
        {
            string dump = Path.Combine(_root, "env.json");
            LspSession s = await StartAsync(Fake("--dump-env", dump));
            await WaitAsync(() => File.Exists(dump));
            var env = JsonNode.Parse(await File.ReadAllTextAsync(dump, Ct))!.AsObject();

            Assert.DoesNotContain(env, kv => secrets.Contains(kv.Key) || kv.Value!.GetValue<string>().Contains("s3cret", StringComparison.Ordinal));
            Assert.DoesNotContain(env.Select(kv => kv.Key), LspEnvironment.IsSecretLike);
            Assert.Equal("/usr/bin:/bin", env["PATH"]!.GetValue<string>());
            Assert.StartsWith(_root, env["HOME"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.StartsWith(_root, env["TMPDIR"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.Equal("1", env["DOTNET_CLI_TELEMETRY_OPTOUT"]!.GetValue<string>());
            Assert.True(s.State == LspSessionState.Starting);
        }
        finally
        {
            foreach (string name in secrets)
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }
    }

    [Theory]
    [InlineData("GH_TOKEN")]
    [InlineData("AWS_ACCESS_KEY_ID_SECRET")]
    [InlineData("AZURE_TENANT_ID")]
    [InlineData("SSH_AGENT_PID")]
    public void A_secret_looking_extra_variable_is_refused(string name)
    {
        _ = Assert.Throws<ArgumentException>(() => LspEnvironment.Build(Path.Combine(_root, "x"), "/bin", null, new Dictionary<string, string> { [name] = "v" }));
    }

    [Fact]
    public async Task An_idle_session_shuts_down_and_its_process_is_gone()
    {
        LspSession s = await StartAsync(Fake(), new LspSessionOptions { AllowUnpinned = true, IdleTimeout = TimeSpan.FromMilliseconds(400) });
        s.MarkReady();

        await WaitAsync(() => s.State == LspSessionState.Stopped);
        _ = await Assert.ThrowsAnyAsync<Exception>(() => s.Client.DefinitionAsync("file:///x/a.cs", 0, 0, Ct));
    }

    [Fact]
    public async Task The_probe_retries_until_the_known_answer_and_gives_up_at_the_deadline()
    {
        LspSession s = await StartAsync(Fake("--ready-after-ms", "900"));
        var probe = new LspProbe("file:///x/a.cs", 0, 0, "Target.cs");

        _ = await Assert.ThrowsAsync<LspTimeoutException>(() => s.Client.ProbeReadyAsync(probe, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(50), Ct));
        TimeSpan took = await s.Client.ProbeReadyAsync(probe, TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(50), Ct);

        Assert.True(took < TimeSpan.FromSeconds(15));
        s.MarkReady();
        Assert.Equal(LspSessionState.Ready, s.State);
    }

    [Fact]
    public async Task A_server_is_started_only_when_every_pin_matches_and_the_registry_keeps_one_session_per_key()
    {
        LspServerDefinition fake = Fake();
        string good = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(fake.Command)));
        LspServerDefinition pinned = fake with { Pins = [new LspPin(fake.Command, good)] };
        LspServerDefinition wrong = fake with { Pins = [new LspPin(fake.Command, new string('0', 64))] };
        LspServerDefinition unknown = fake with { Pins = [new LspPin(fake.Command, null)] };
        LspServerDefinition missing = fake with { Pins = [new LspPin(Path.Combine(_root, "nope"), good)] };

        Assert.Equal(["match"], LspPins.Check(pinned).Select(c => c.Outcome));
        Assert.Equal(["mismatch"], LspPins.Check(wrong).Select(c => c.Outcome));
        Assert.Equal(["unpinned"], LspPins.Check(unknown).Select(c => c.Outcome));
        Assert.Equal(["missing"], LspPins.Check(missing).Select(c => c.Outcome));
        foreach (LspServerDefinition bad in new[] { wrong, unknown, missing })
        {
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(bad, new LspSessionOptions()));
        }

        await using var registry = new LspSessionRegistry(maxSessions: 2);
        LspSession a = await registry.GetOrStartAsync("o/r#1", "csharp", () => StartAsync(pinned, new LspSessionOptions()), Ct);
        LspSession again = await registry.GetOrStartAsync("o/r#1", "csharp", () => throw new InvalidOperationException("not again"), Ct);
        _ = await registry.GetOrStartAsync("o/r#1", "typescript", () => StartAsync(pinned, new LspSessionOptions()), Ct);
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => registry.GetOrStartAsync("o/r#2", "csharp", () => StartAsync(pinned, new LspSessionOptions()), Ct));

        Assert.Same(a, again);
        await registry.StopPullRequestAsync("o/r#1");
        Assert.Equal(LspSessionState.Stopped, a.State);
    }

    public static TheoryData<string, int, int, bool> Columns { get; } = new()
    {
        { "abc\ndef", 2, 2, true },
        { "a😀b", 1, 1, true },
        { "a😀b", 1, 2, false },
        { "a😀b", 1, 3, true },
        { "abc", 1, 3, true },
        { "abc", 1, 4, false },
        { "abc\r\ndef", 2, 3, true },
        { "abc\r\ndef", 3, 0, false },
    };

    [Theory]
    [MemberData(nameof(Columns))]
    public void Viewer_columns_are_checked_against_the_files_own_utf16_text(string text, int line, int column, bool valid)
    {
        (int Line, int Character)? position = LspText.ToLspPosition(text, line, column);

        Assert.Equal(valid ? (line - 1, column) : null, position);
        Assert.Null(LspText.ToLspPosition(text, 0, 0));
    }

    public static TheoryData<string, string> BadFrames { get; } = new()
    {
        { "Content-Type: x\r\n\r\n{}", "no length" },
        { "Content-Length: 2\r\nContent-Length: 2\r\n\r\n{}", "repeated" },
        { "Content-Length: -1\r\n\r\n{}", "negative" },
        { "Content-Length: 99999999999\r\n\r\n{}", "too long a number" },
        { "Content-Length: 2000000\r\n\r\n{}", "over the bound" },
        { "Content-Length: 10\r\n\r\n{}", "truncated body" },
        { "Content-Length: 2\r\n\r\n[]", "not an object" },
        { "Content-Length: 17\r\n\r\n{\"a\":1,\"a\":2,\"b\"}", "duplicate member" },
        { "Content-Length: 2\r\n", "truncated header" },
    };

    [Theory]
    [MemberData(nameof(BadFrames))]
    public async Task Malformed_framing_is_a_protocol_error(string wire, string name)
    {
        Assert.NotEmpty(name);
        using var transport = new LspTransport(new OneByteStream(Encoding.UTF8.GetBytes(wire)), Stream.Null, maxMessageBytes: 1024 * 1024);

        _ = await Assert.ThrowsAsync<LspProtocolException>(() => transport.ReadAsync(Ct));
    }

    [Fact]
    public async Task A_good_frame_split_at_every_byte_reads_and_a_clean_end_is_null()
    {
        using var transport = new LspTransport(new OneByteStream(Encoding.UTF8.GetBytes("content-length: 14\r\nX-Other: y\r\n\r\n{\"id\":1,\"a\":2}")), Stream.Null);

        Assert.Equal(1, (await transport.ReadAsync(Ct))!["id"]!.GetValue<int>());
        Assert.Null(await transport.ReadAsync(Ct));
    }

    [Fact]
    public void The_client_has_no_network_types_and_no_reference_to_the_other_projects()
    {
        string[] referenced = [.. typeof(LspClient).Assembly.GetReferencedAssemblies().Select(a => a.Name!)];

        Assert.DoesNotContain(referenced, n => n is "System.Net.Http" or "System.Net.Sockets" or "System.Net.Security" or "PrTooling.GitHub" or "PrTooling.Cli" or "PrTooling.Store");
        Assert.NotNull(typeof(LspClient).Assembly.GetCustomAttribute<AssemblyTitleAttribute>());
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        DateTime limit = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "timed out waiting");
            await Task.Delay(50, Ct);
        }
    }

    private sealed class OneByteStream(byte[] data) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => data.Length;

        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= data.Length || count == 0)
            {
                return 0;
            }

            buffer[offset] = data[_position++];
            return 1;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
