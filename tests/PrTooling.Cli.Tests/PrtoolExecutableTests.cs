using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PrTooling.Cli.Tests;

/// <summary>
/// Runs the real <c>prtool</c> apphost from the Cli project's own build output
/// (src/PrTooling.Cli/bin/&lt;config&gt;/&lt;tfm&gt;/), not CliApp in-process (Elrond W1-R1).
/// No shell: the process is started directly with an argument list.
/// </summary>
public sealed partial class PrtoolExecutableTests
{
    private const string SolutionFileName = "PrTooling.slnx";

    [Fact]
    public async Task Built_prtool_prints_version_and_source_revision()
    {
        var startInfo = new ProcessStartInfo(PrtoolPath())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("--version");
        startInfo.Environment.Remove("OTEL_EXPORTER_OTLP_ENDPOINT");
        if (!startInfo.Environment.TryGetValue("DOTNET_ROOT", out string? dotnetRoot) || string.IsNullOrEmpty(dotnetRoot))
        {
            // The apphost locates the runtime through DOTNET_ROOT or the default install location;
            // point it at the runtime running this test so a non-default install also works.
            startInfo.Environment["DOTNET_ROOT"] = DotnetRootOfCurrentRuntime();
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("prtool did not start.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        string output = (await stdout).Trim();
        Assert.Equal(string.Empty, await stderr);
        Assert.Equal(0, process.ExitCode);
        Assert.Matches(VersionPattern(), output);
        Assert.Equal(CliApp.Version, output);
    }

    /// <summary>0.1.0 (Directory.Build.props) plus the full git commit SHA the SDK stamps as source revision.</summary>
    [GeneratedRegex("^0\\.1\\.0\\+[0-9a-f]{40}$")]
    private static partial Regex VersionPattern();

    private static string PrtoolPath()
    {
        string root = FindRoot();
        string testProjectDirectory = Path.Combine(root, "tests", "PrTooling.Cli.Tests");
        string outputRelative = Path.GetRelativePath(testProjectDirectory, AppContext.BaseDirectory);
        string fileName = OperatingSystem.IsWindows() ? "prtool.exe" : "prtool";
        string path = Path.GetFullPath(Path.Combine(root, "src", "PrTooling.Cli", outputRelative, fileName));
        Assert.True(File.Exists(path), $"Built prtool not found at {path}; build the solution first.");
        return path;
    }

    private static string DotnetRootOfCurrentRuntime()
    {
        // <root>/shared/Microsoft.NETCore.App/<version>/System.Private.CoreLib.dll
        string runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return Path.GetFullPath(Path.Combine(runtimeDirectory, "..", "..", ".."));
    }

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFileName)))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"Could not find {SolutionFileName} above the test output directory.");
    }
}
