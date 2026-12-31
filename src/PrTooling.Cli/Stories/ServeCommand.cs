using System.CommandLine;
using PrTooling.Cli.Configuration;

namespace PrTooling.Cli.Stories;

/// <summary>
/// <c>prtool serve [--port &lt;n&gt;]</c>: serves the story pages from <c>stories/</c> and <c>fixtures/raw/</c> in
/// the solution root on <c>127.0.0.1</c> only, with local review marking (see <see cref="StoryServer"/>). Prints one login URL
/// that carries a per-run token; stops on Ctrl+C. Exit codes: 0 stopped, 2 usage or refusal.
/// </summary>
internal static class ServeCommand
{
    public const string Name = "serve";
    public const int UsageExitCode = 2;

    /// <summary>The default loopback port: fixed, so the browser's saved preferences (localStorage is per origin) survive a restart.</summary>
    public const int DefaultPort = 47615;

    public static Command Create(CliHost host)
    {
        var port = new Option<int>("--port") { Description = $"Loopback port: 0 for a free one, or 1024 to 65535. Default: {DefaultPort} (fixed, so the browser keeps its saved preferences between runs).", DefaultValueFactory = _ => DefaultPort };
        var root = new Option<string?>("--root") { Description = "Serve the stories, snapshots and review progress from this directory instead of the solution root (it must hold stories/ and fixtures/raw/). For tests and demos." };
        var command = new Command(Name, "Serve the story pages on 127.0.0.1 for a local browser, with local review marking. Ctrl+C stops it. Exit 0 stopped, 2 usage or refusal.");
        command.Options.Add(port);
        command.Options.Add(root);
        command.SetAction(async (parseResult, cancellation) => await RunAsync(
            host,
            parseResult.GetValue(port),
            parseResult.GetValue(root),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error,
            cancellation));
        return command;
    }

    internal static async Task<int> RunAsync(CliHost host, int port, string? rootOverride, TextWriter output, TextWriter error, CancellationToken cancellation)
    {
        if (port is < 0 or > 65535 || (port is > 0 and < 1024))
        {
            error.WriteLine("error: --port must be 0 (a free port) or 1024 to 65535.");
            return UsageExitCode;
        }

        string? root = SolutionLocator.SolutionRoot(host.StartDirectory);
        string? canonicalRoot = root is null ? null : PurgeCommand.RealPath(root);
        if (canonicalRoot is null)
        {
            error.WriteLine($"error: no {SolutionLocator.SolutionFileName} at or above the prtool binary, so the stories root cannot be found.");
            return UsageExitCode;
        }

        string web = canonicalRoot + "/web/dist";
        string dataRoot = canonicalRoot;
        if (rootOverride is not null)
        {
            string fullOverride = Path.IsPathFullyQualified(rootOverride) ? rootOverride : Path.GetFullPath(rootOverride, host.CurrentDirectory());
            string? realOverride = Directory.Exists(fullOverride) ? PurgeCommand.RealPath(fullOverride) : null;
            if (realOverride is null)
            {
                error.WriteLine("error: --root is not an existing directory.");
                return UsageExitCode;
            }

            dataRoot = realOverride;
        }

        string stories = dataRoot + "/stories";
        string raw = dataRoot + "/fixtures/raw";
        string reviews = dataRoot + "/reviews";
        if (!Directory.Exists(stories) || !Directory.Exists(raw)
            || !string.Equals(PurgeCommand.RealPath(stories), stories, StringComparison.Ordinal)
            || !string.Equals(PurgeCommand.RealPath(raw), raw, StringComparison.Ordinal))
        {
            error.WriteLine("error: stories/ and fixtures/raw/ must both exist under the solution root and not be links. Run prtool story path <owner/repo#n> and prtool fetch first.");
            return UsageExitCode;
        }

        try
        {
            using var server = new StoryServer(host, stories, raw, reviews, web, port);
            server.Start();
            output.WriteLine("Serving stories on http://127.0.0.1:" + server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/ (this machine only; the port is fixed, so saved browser preferences survive a restart, use --port 0 for a random one; your review progress is saved locally under reviews/).");
            output.WriteLine("Open this URL once; it holds this run's login token. Do not share it:");
            output.WriteLine(server.LoginUri.ToString());
            output.WriteLine("Ctrl+C to stop.");
            await StoryServer.WaitAsync(cancellation).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is System.Net.HttpListenerException or InvalidOperationException)
        {
            error.WriteLine($"error: could not listen on 127.0.0.1:{port} ({ex.GetType().Name}); the port is busy (is prtool serve already running?). Use --port 0 for a free port or another --port.");
            return UsageExitCode;
        }
    }
}
