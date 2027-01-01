using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace PrTooling.Lsp;

/// <summary>Where a session is in its life.</summary>
public enum LspSessionState
{
    /// <summary>Started; the server may still be loading (use <see cref="LspClient.ProbeReadyAsync"/>).</summary>
    Starting,

    /// <summary>The caller marked it ready after a successful probe.</summary>
    Ready,

    /// <summary>The server exited or broke the protocol; <see cref="LspSession.FailureReason"/> says which.</summary>
    Failed,

    /// <summary>Stopped on request or after the idle timeout.</summary>
    Stopped,
}

/// <summary>Session limits.</summary>
public sealed record LspSessionOptions
{
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>How long a graceful shutdown may take before the process tree is killed.</summary>
    public TimeSpan ShutdownGrace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Start a server whose pins are unknown or do not match (<c>--allow-unpinned-lsp</c>). Off by default.</summary>
    public bool AllowUnpinned { get; init; }

    public LspClientOptions Client { get; init; } = new();
}

/// <summary>
/// One language server process for one (pull request, language): started with an absolute command after its pins match, in a scrubbed environment, with the worktree
/// as its working directory. Idle timeout, crash detection, a bounded sanitised stderr tail, graceful stop then kill. It never sends edits.
/// </summary>
public sealed partial class LspSession : IAsyncDisposable
{
    private const int StderrLines = 20;
    private const int StderrLineLength = 300;

    private readonly Process _process;
    private readonly Timer _idle;
    private readonly TimeSpan _idleTimeout;
    private readonly TimeSpan _grace;
    private readonly Queue<string> _stderr = new();
    private int _state;
    private volatile string? _failure;

    private LspSession(Process process, LspClient client, LspSessionOptions options)
    {
        _process = process;
        Client = client;
        _idleTimeout = options.IdleTimeout;
        _grace = options.ShutdownGrace;
        _idle = new Timer(_ => _ = StopAsync(), null, options.IdleTimeout, Timeout.InfiniteTimeSpan);
    }

    public LspClient Client { get; }

    public LspSessionState State => (LspSessionState)Volatile.Read(ref _state);

    public string? FailureReason => _failure;

    /// <summary>The last lines the server wrote to stderr, control characters removed, each cut to 300 characters.</summary>
    public IReadOnlyList<string> StderrTail
    {
        get
        {
            lock (_stderr)
            {
                return [.. _stderr];
            }
        }
    }

    /// <summary>Starts the server and completes <c>initialize</c>. Throws <see cref="InvalidOperationException"/> for a missing command or failed pin (nothing is started).</summary>
    public static async Task<LspSession> StartAsync(
        LspServerDefinition definition,
        string workspaceRoot,
        string sessionDirectory,
        IReadOnlyDictionary<string, string> environment,
        IReadOnlyList<string> extraArguments,
        LspSessionOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);
        if (!definition.CommandExists)
        {
            throw new InvalidOperationException($"{definition.Id} is not installed at its configured path. Run 'prtool lsp doctor'.");
        }

        IReadOnlyList<LspPinCheck> pins = LspPins.Check(definition);
        if (!options.AllowUnpinned && !LspPins.AllMatch(pins))
        {
            throw new InvalidOperationException($"{definition.Id} does not match its pinned version {definition.PinnedVersion}. Run 'prtool lsp doctor'.");
        }

        var startInfo = new ProcessStartInfo(definition.Command)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workspaceRoot,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in definition.Arguments.Concat(extraArguments))
        {
            startInfo.ArgumentList.Add(argument.Replace("{session}", sessionDirectory, StringComparison.Ordinal).Replace("{workspace}", workspaceRoot, StringComparison.Ordinal));
        }

        startInfo.Environment.Clear();
        foreach ((string name, string value) in environment)
        {
            startInfo.Environment[name] = value;
        }

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        _ = process.Start();
        var client = new LspClient(process.StandardOutput.BaseStream, process.StandardInput.BaseStream, options.Client);
        var session = new LspSession(process, client, options);
        session.WatchStderr();
        process.Exited += (_, _) => session.OnExited();
        client.Start();
        _ = client.Completion.ContinueWith(_ => session.OnExited(), TaskScheduler.Default);
        try
        {
            string root = new Uri(workspaceRoot.EndsWith(Path.DirectorySeparatorChar) ? workspaceRoot : workspaceRoot + Path.DirectorySeparatorChar).AbsoluteUri;
            _ = await client.InitializeAsync(root, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await session.StopAsync().ConfigureAwait(false);
            throw;
        }

        return session;
    }

    /// <summary>Marks the session ready (call after <see cref="LspClient.ProbeReadyAsync"/> succeeds).</summary>
    public void MarkReady() => _ = Interlocked.CompareExchange(ref _state, (int)LspSessionState.Ready, (int)LspSessionState.Starting);

    /// <summary>Restarts the idle timer; call on every request.</summary>
    public void Touch()
    {
        if (State is LspSessionState.Starting or LspSessionState.Ready)
        {
            _ = _idle.Change(_idleTimeout, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Shutdown, exit, then kill the process tree after the grace period. Safe to call more than once.</summary>
    public async Task StopAsync()
    {
        int previous = Interlocked.Exchange(ref _state, (int)LspSessionState.Stopped);
        if (previous == (int)LspSessionState.Stopped)
        {
            return;
        }

        _ = _idle.Change(Timeout.Infinite, Timeout.Infinite);
        try
        {
            if (previous != (int)LspSessionState.Failed && !_process.HasExited)
            {
                using var cts = new CancellationTokenSource(_grace);
                await Client.ShutdownAsync(cts.Token).ConfigureAwait(false);
                await _process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or LspServerExitedException or LspTimeoutException or LspRequestException or IOException or InvalidOperationException)
        {
            // Fall through to the kill.
        }
        finally
        {
            Kill();
            Client.Dispose();
            await _idle.DisposeAsync().ConfigureAwait(false);
            _process.Dispose();
        }
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private void OnExited()
    {
        if (Interlocked.CompareExchange(ref _state, (int)LspSessionState.Failed, (int)LspSessionState.Starting) == (int)LspSessionState.Starting
            || Interlocked.CompareExchange(ref _state, (int)LspSessionState.Failed, (int)LspSessionState.Ready) == (int)LspSessionState.Ready)
        {
            _failure = Client.ExitReason ?? "The language server exited.";
        }
    }

    private void WatchStderr()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                string? line;
                while ((line = await _process.StandardError.ReadLineAsync().ConfigureAwait(false)) is not null)
                {
                    string clean = ControlCharacters().Replace(line, string.Empty);
                    if (clean.Length > StderrLineLength)
                    {
                        clean = clean[..StderrLineLength];
                    }

                    lock (_stderr)
                    {
                        _stderr.Enqueue(clean);
                        while (_stderr.Count > StderrLines)
                        {
                            _ = _stderr.Dequeue();
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // The process is gone.
            }
        });
    }

    private void Kill()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
    }

    [GeneratedRegex(@"\p{C}", RegexOptions.CultureInvariant)]
    private static partial Regex ControlCharacters();
}

/// <summary>At most one session per (pull request, language) and a total cap; the registry starts them on first use and stops them all on exit.</summary>
public sealed class LspSessionRegistry(int maxSessions = 2) : IAsyncDisposable
{
    private readonly Dictionary<string, LspSession> _sessions = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<LspSession> GetOrStartAsync(string pullRequest, string language, Func<Task<LspSession>> start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);
        string key = pullRequest + "|" + language;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sessions.TryGetValue(key, out LspSession? existing) && existing.State is LspSessionState.Starting or LspSessionState.Ready)
            {
                return existing;
            }

            _ = _sessions.Remove(key);
            foreach (string dead in _sessions.Where(s => s.Value.State is LspSessionState.Failed or LspSessionState.Stopped).Select(s => s.Key).ToList())
            {
                _ = _sessions.Remove(dead);
            }

            if (_sessions.Count >= maxSessions)
            {
                throw new InvalidOperationException("Too many language servers are running; stop one first.");
            }

            LspSession created = await start().ConfigureAwait(false);
            _sessions[key] = created;
            return created;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Stops every session of a pull request (before its worktree is deleted).</summary>
    public async Task StopPullRequestAsync(string pullRequest)
    {
        List<LspSession> stopping;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            string prefix = pullRequest + "|";
            stopping = [.. _sessions.Where(s => s.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(s => s.Value)];
            foreach (string key in _sessions.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                _ = _sessions.Remove(key);
            }
        }
        finally
        {
            _ = _gate.Release();
        }

        foreach (LspSession session in stopping)
        {
            await session.StopAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (LspSession session in _sessions.Values.ToList())
        {
            await session.StopAsync().ConfigureAwait(false);
        }

        _sessions.Clear();
        _gate.Dispose();
    }
}
