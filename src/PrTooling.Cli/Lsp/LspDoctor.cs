using System.Globalization;
using PrTooling.GitHub;
using PrTooling.GitHub.Processes;
using PrTooling.Lsp;

namespace PrTooling.Cli.Lsp;

/// <summary>
/// <c>prtool lsp doctor</c> (docs/design/lsp.md, "Obtaining and pinning"): for each configured server, whether it exists at its absolute path, whether its files hash to the pins, and what
/// <c>--version</c> says (run once, with the built environment and a short limit). Read-only: it downloads nothing and prints the install commands as text only. Exit 1 when a required server is not OK.
/// </summary>
internal static class LspDoctor
{
    public const int NotReadyExitCode = 1;

    public static async Task<int> RunAsync(
        IReadOnlyList<LspServerDefinition> servers, IProcessRunner runner, string path, string? dotnetRoot, string scratchDirectory, IGhStderrRedactor redactor, TextWriter output, CancellationToken cancellationToken)
    {
        int exit = 0;
        var hints = new List<string>();
        foreach (LspServerDefinition server in servers)
        {
            string status = "OK";
            var lines = new List<string>();
            if (!server.CommandExists)
            {
                status = "MISSING";
                lines.Add("path: " + server.Command + " (not found)");
            }
            else
            {
                lines.Add("path: " + server.Command);
                IReadOnlyList<LspPinCheck> pins = LspPins.Check(server);
                foreach (LspPinCheck pin in pins)
                {
                    lines.Add($"pin {Path.GetFileName(pin.File)}: {pin.Outcome}");
                }

                if (pins.Any(p => p.Outcome == LspPins.Missing))
                {
                    status = "MISSING";
                }
                else if (pins.Any(p => p.Outcome == LspPins.Mismatch))
                {
                    status = "PIN-MISMATCH";
                }
                else if (!LspPins.AllMatch(pins))
                {
                    status = "UNPINNED";
                }

                if (status is "OK" or "UNPINNED" && server.VersionArguments is not null)
                {
                    string version = await ProbeVersionAsync(server, runner, path, dotnetRoot, scratchDirectory, redactor, cancellationToken).ConfigureAwait(false);
                    lines.Add("version: " + version);
                    if (!version.Contains(server.PinnedVersion.Split(' ')[0], StringComparison.Ordinal))
                    {
                        status = "VERSION-MISMATCH";
                    }
                }
                else if (server.VersionArguments is null)
                {
                    lines.Add("version: not probed (no version switch); the pin is the check");
                }
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{server.Id} ({server.Language}, pinned {server.PinnedVersion}){(server.Required ? string.Empty : " [optional alternative]")}: {status}"));
            foreach (string line in lines)
            {
                output.WriteLine("  " + line);
            }

            if (status != "OK")
            {
                hints.Add($"  {server.Id}: {server.InstallHint}");
                if (server.Required)
                {
                    exit = NotReadyExitCode;
                }
            }
        }

        if (hints.Count > 0)
        {
            output.WriteLine("How to install (text only; prtool never downloads or installs anything):");
            foreach (string hint in hints)
            {
                output.WriteLine(hint);
            }
        }

        output.WriteLine(exit == 0 ? "All required servers are ready." : "A required server is not ready.");
        return exit;
    }

    private static async Task<string> ProbeVersionAsync(
        LspServerDefinition server, IProcessRunner runner, string path, string? dotnetRoot, string scratchDirectory, IGhStderrRedactor redactor, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(scratchDirectory);
        IReadOnlyDictionary<string, string> environment = LspEnvironment.Build(scratchDirectory, path, dotnetRoot);
        var request = new ProcessRequest(
            server.Command,
            [.. server.VersionArguments!],
            environment.ToDictionary(kv => kv.Key, kv => (string?)kv.Value, StringComparer.Ordinal),
            TimeSpan.FromSeconds(20),
            64 * 1024,
            InheritedAllowlist: [],
            WorkingDirectory: scratchDirectory);
        ProcessResult result = await runner.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (result.Outcome != ProcessOutcome.Exited || result.ExitCode != 0)
        {
            return "could not run (" + result.Outcome + (result.Outcome == ProcessOutcome.Exited ? ", exit " + result.ExitCode : string.Empty) + ")";
        }

        string line = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        return redactor.Redact(line);
    }
}
