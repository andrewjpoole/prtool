using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Tests.Configuration;

/// <summary>
/// A private temporary directory (0700 on Unix) holding a stub prtool solution root
/// (<c>solution/PrTooling.slnx</c>) and a build-output-like start directory below it.
/// Synthetic values only (M0-plan WI-05 (e)).
/// </summary>
internal sealed class ConfigTestTree : IDisposable
{
    public const string ValidRepository = "example-org/example-repo";
    public const string ValidHost = "gateway.example.net";
    public const string ValidBoth = """{ "allowedRepositories": ["example-org/example-repo"], "llm": { "allowedHosts": ["gateway.example.net"] } }""";
    public const string OnlyRepositories = """{ "allowedRepositories": ["example-org/example-repo"] }""";
    public const string OnlyHosts = """{ "llm": { "allowedHosts": ["gateway.example.net"] } }""";

    private const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public ConfigTestTree(bool withSolution = true)
    {
        Root = CreatePrivateDirectory(Path.Combine(Path.GetTempPath(), "prtool-cfg-" + Guid.NewGuid().ToString("N")));
        Root = new DirectoryInfo(Root).FullName;
        SolutionRoot = Path.Combine(Root, "solution");
        StartDirectory = Path.Combine(SolutionRoot, "src", "PrTooling.Cli", "bin", "Release", "net10.0");
        CreatePrivateDirectory(StartDirectory);
        if (withSolution)
        {
            File.WriteAllText(Path.Combine(SolutionRoot, "PrTooling.slnx"), "<Solution />\n");
        }
    }

    public string Root { get; }

    public string SolutionRoot { get; }

    public string StartDirectory { get; }

    public string SolutionConfigPath => Path.Combine(SolutionRoot, "prtool.local.json");

    public string WriteSolutionConfig(string json) => WriteFile(SolutionConfigPath, json);

    /// <summary>Writes a file with mode 0600, creating private parent directories.</summary>
    public string WriteFile(string path, string content, UnixFileMode? mode = null)
    {
        string full = Path.IsPathRooted(path) ? path : Path.Combine(Root, path);
        CreatePrivateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(full, mode ?? PrivateFile);
        }

        return full;
    }

    /// <summary>
    /// A fake benchmark checkout: its own .git directory and a planted prtool.local.json that
    /// lists other values (threat model T-CR-8).
    /// </summary>
    public string CreatePlantedCheckout()
    {
        string checkout = Path.Combine(Root, "checkout");
        CreatePrivateDirectory(Path.Combine(checkout, ".git"));
        WriteFile(
            Path.Combine(checkout, "prtool.local.json"),
            """{ "allowedRepositories": ["planted-org/planted-repo"], "llm": { "allowedHosts": ["planted.example.net"] } }""");
        File.WriteAllText(Path.Combine(checkout, "PrTooling.slnx"), "<Solution />\n");
        return checkout;
    }

    public CliHost Host(FakeProcessRunner runner, string? currentDirectory = null) =>
        new(StartDirectory, () => currentDirectory ?? Root, runner);

    public static string CreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, PrivateDirectory);
        }

        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup of a temporary directory.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort cleanup of a temporary directory.
        }
    }
}

/// <summary>The fake gh process boundary for CLI tests: records requests; never starts a process.</summary>
internal sealed class FakeProcessRunner(Func<ProcessRequest, ProcessResult>? handler = null) : IProcessRunner
{
    public List<ProcessRequest> Requests { get; } = [];

    /// <summary>gh --version and gh auth status succeed; everything else returns "{}".</summary>
    public static FakeProcessRunner HealthyGh() => new(r => r.Arguments[0] == "--version"
        ? new ProcessResult(ProcessOutcome.Exited, 0, "gh version 2.99.0 (2026-01-01)\n", string.Empty)
        : new ProcessResult(ProcessOutcome.Exited, 0, "{}", string.Empty));

    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(handler?.Invoke(request) ?? new ProcessResult(ProcessOutcome.Exited, 0, string.Empty, string.Empty));
    }
}
