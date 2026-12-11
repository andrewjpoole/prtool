using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PrTooling.Llm.Tests;

/// <summary>
/// Tests that change process-wide proxy state (<see cref="HttpClient.DefaultProxy"/> and the proxy
/// environment variables). They run alone, after every parallel test in the assembly.
/// </summary>
[CollectionDefinition(nameof(SerialProxyTests), DisableParallelization = true)]
public sealed class SerialProxyTests;

/// <summary>
/// Faramir WI-08 B1 and A2, on real sockets. A loopback canary listener stands in for a proxy taken from
/// the process. The production transport must connect to the gateway itself, never to the canary, and must
/// send no trace context.
/// </summary>
[Collection(nameof(SerialProxyTests))]
public sealed class ProxyIsolationTests
{
    [Fact]
    public async Task Process_proxy_settings_are_ignored_and_no_trace_context_reaches_the_gateway()
    {
        using var canary = new TcpListener(IPAddress.Loopback, 0);
        canary.Start();
        int canaryPort = ((IPEndPoint)canary.LocalEndpoint).Port;
        int canaryConnections = 0;
        Task canaryLoop = AcceptAndCloseAsync(canary, () => Interlocked.Increment(ref canaryConnections));

        using var gateway = new LoopbackGateway();
        string secret = TestValues.Canary("proxy");
        string promptMarker = TestValues.Canary("prompt");
        LlmSettings settings = TestValues.Settings(secret, gateway.BaseUrl, ["127.0.0.1"]);

        using (new GlobalProxyOverride(new Uri($"http://127.0.0.1:{canaryPort.ToString(CultureInfo.InvariantCulture)}/")))
        using (Activity activity = new Activity("proxy-probe").SetIdFormat(ActivityIdFormat.W3C).AddBaggage("probe", "value").Start())
        using (var client = new LlmClient(settings, LlmHttp.CreatePrimaryHandler(), TestValues.NoWait()))
        {
            Assert.Same(activity, Activity.Current);
            Assert.Equal("pong", (await client.CompleteAsync(TestValues.Prompt(promptMarker), 16, TestValues.Ct)).Text);
            Assert.Equal(200, await client.ProbeAsync(TestValues.Ct));
        }

        canary.Stop();
        await Task.WhenAny(canaryLoop, Task.Delay(1000, TestValues.Ct));

        Assert.Equal(0, Volatile.Read(ref canaryConnections));
        string[] requests = gateway.Requests;
        Assert.Equal(2, requests.Length);
        Assert.StartsWith("POST /v1/messages HTTP/1.1\r\n", requests[0], StringComparison.Ordinal);
        Assert.Contains(secret, requests[0], StringComparison.Ordinal);
        Assert.Contains(promptMarker, requests[0], StringComparison.Ordinal);
        Assert.StartsWith("HEAD / HTTP/1.1\r\n", requests[1], StringComparison.Ordinal);
        foreach (string request in requests)
        {
            Assert.DoesNotContain("traceparent", request, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tracestate", request, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("baggage", request, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Request-Id", request, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void The_proxy_override_restores_the_default_proxy_and_every_variable()
    {
        // Guards the test-side restore: a leaked canary proxy would reach every later test in the process.
        IWebProxy before = HttpClient.DefaultProxy;
        Dictionary<string, string?> saved = GlobalProxyOverride.Variables.ToDictionary(v => v, Environment.GetEnvironmentVariable, StringComparer.Ordinal);

        using (new GlobalProxyOverride(new Uri("http://127.0.0.1:9/")))
        {
            Assert.NotSame(before, HttpClient.DefaultProxy);
            Assert.Equal("http://127.0.0.1:9/", Environment.GetEnvironmentVariable("HTTP_PROXY"));
            Assert.Null(Environment.GetEnvironmentVariable("NO_PROXY"));
        }

        Assert.Same(before, HttpClient.DefaultProxy);
        foreach ((string name, string? value) in saved)
        {
            // Values are compared, never printed: a real proxy URL can carry credentials.
            Assert.True(string.Equals(value, Environment.GetEnvironmentVariable(name), StringComparison.Ordinal), $"{name} was not restored.");
        }
    }

    private static async Task AcceptAndCloseAsync(TcpListener listener, Action onConnection)
    {
        try
        {
            while (true)
            {
                using TcpClient connection = await listener.AcceptTcpClientAsync();
                onConnection();
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Listener stopped.
        }
    }
}

/// <summary>
/// Points every process-wide proxy source at one proxy URI and restores all of them on dispose.
/// <see cref="HttpClient.DefaultProxy"/> is replaced with a proxy that never bypasses (loopback included).
/// The environment variables are also set, but the runtime reads them only once, when it first builds the
/// default proxy, so in-process they matter only if nothing has built it yet.
/// </summary>
internal sealed class GlobalProxyOverride : IDisposable
{
    public static readonly string[] ProxyVariables = ["HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy"];

    public static readonly string[] BypassVariables = ["NO_PROXY", "no_proxy"];

    public static readonly string[] Variables = [.. ProxyVariables, .. BypassVariables];

    private readonly IWebProxy _savedProxy;
    private readonly Dictionary<string, string?> _savedVariables;

    public GlobalProxyOverride(Uri proxy)
    {
        _savedProxy = HttpClient.DefaultProxy;
        _savedVariables = Variables.ToDictionary(v => v, Environment.GetEnvironmentVariable, StringComparer.Ordinal);
        try
        {
            foreach (string name in ProxyVariables)
            {
                Environment.SetEnvironmentVariable(name, proxy.AbsoluteUri);
            }

            foreach (string name in BypassVariables)
            {
                Environment.SetEnvironmentVariable(name, null);
            }

            HttpClient.DefaultProxy = new NeverBypassProxy(proxy);
        }
        catch
        {
            Restore();
            throw;
        }
    }

    public void Dispose() => Restore();

    private void Restore()
    {
        HttpClient.DefaultProxy = _savedProxy;
        foreach ((string name, string? value) in _savedVariables)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    private sealed class NeverBypassProxy(Uri proxy) : IWebProxy
    {
        public ICredentials? Credentials { get; set; }

        public Uri GetProxy(Uri destination) => proxy;

        public bool IsBypassed(Uri host) => false;
    }
}

/// <summary>
/// A loopback HTTP/1.1 gateway: one request per connection (<c>Connection: close</c>). Records each raw
/// request (head and body); answers POST with a valid Messages reply and anything else with an empty 200.
/// </summary>
internal sealed class LoopbackGateway : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<string> _requests = [];
    private readonly Task _loop;

    public LoopbackGateway()
    {
        _listener.Start();
        BaseUrl = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture)}";
        _loop = ServeAsync();
    }

    public string BaseUrl { get; }

    public string[] Requests
    {
        get
        {
            lock (_requests)
            {
                return [.. _requests];
            }
        }
    }

    public void Dispose()
    {
        _listener.Stop();
        _loop.Wait(TimeSpan.FromSeconds(2));
        _listener.Dispose();
    }

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                using TcpClient connection = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                await ServeOneAsync(connection.GetStream()).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException or IOException)
        {
            // Listener stopped or client went away.
        }
    }

    private async Task ServeOneAsync(NetworkStream stream)
    {
        var received = new List<byte>();
        var buffer = new byte[64 * 1024];
        int headEnd;
        while ((headEnd = IndexOfHeadEnd(received)) < 0)
        {
            int read = await stream.ReadAsync(buffer).ConfigureAwait(false);
            if (read == 0)
            {
                return;
            }

            received.AddRange(buffer.AsSpan(0, read));
        }

        string head = Encoding.ASCII.GetString(received.ToArray(), 0, headEnd);
        int contentLength = ContentLength(head);
        while (received.Count < headEnd + contentLength)
        {
            int read = await stream.ReadAsync(buffer).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            received.AddRange(buffer.AsSpan(0, read));
        }

        lock (_requests)
        {
            _requests.Add(Encoding.UTF8.GetString(received.ToArray()));
        }

        byte[] body = head.StartsWith("POST ", StringComparison.Ordinal) ? Encoding.UTF8.GetBytes(TestValues.ValidResponse) : [];
        string contentType = body.Length > 0 ? "Content-Type: application/json\r\n" : string.Empty;
        byte[] responseHead = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 200 OK\r\n{contentType}Content-Length: {body.Length.ToString(CultureInfo.InvariantCulture)}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(responseHead).ConfigureAwait(false);
        await stream.WriteAsync(body).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    private static int IndexOfHeadEnd(List<byte> data)
    {
        for (int i = 3; i < data.Count; i++)
        {
            if (data[i - 3] == '\r' && data[i - 2] == '\n' && data[i - 1] == '\r' && data[i] == '\n')
            {
                return i + 1;
            }
        }

        return -1;
    }

    private static int ContentLength(string head)
    {
        foreach (string line in head.Split("\r\n"))
        {
            const string Prefix = "Content-Length:";
            if (line.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                return int.Parse(line.AsSpan(Prefix.Length).Trim(), NumberStyles.None, CultureInfo.InvariantCulture);
            }
        }

        return 0;
    }
}
