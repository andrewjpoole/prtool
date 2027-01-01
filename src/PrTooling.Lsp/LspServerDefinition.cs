using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace PrTooling.Lsp;

/// <summary>A file of a server install and the SHA-256 it must have (lower-case hex), or null when no pin is known.</summary>
public sealed record LspPin(string File, string? Sha256);

/// <summary>
/// One language server as configuration (docs/design/lsp.md, "Servers"): an absolute command (never looked up by a bare name), launch arguments, the pinned version and the
/// files that must hash to the pinned values. <c>{session}</c> and <c>{workspace}</c> in an argument are replaced by the session and worktree directories.
/// </summary>
public sealed record LspServerDefinition(
    string Id,
    string Language,
    string PinnedVersion,
    string Command,
    IReadOnlyList<string> Arguments,
    IReadOnlyList<LspPin> Pins,
    IReadOnlyList<string>? VersionArguments,
    string InstallHint,
    bool Required)
{
    /// <summary>True when the command is an absolute path that exists.</summary>
    public bool CommandExists => Path.IsPathFullyQualified(Command) && File.Exists(Command);
}

/// <summary>The result of checking a definition's pins.</summary>
public sealed record LspPinCheck(string File, string Outcome, string? Actual);

/// <summary>Pin verification: a hash of the installed file, compared with the pin.</summary>
public static class LspPins
{
    public const string Match = "match";
    public const string Mismatch = "mismatch";
    public const string Missing = "missing";
    public const string Unpinned = "unpinned";

    public static IReadOnlyList<LspPinCheck> Check(LspServerDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var results = new List<LspPinCheck>();
        foreach (LspPin pin in definition.Pins)
        {
            if (!File.Exists(pin.File))
            {
                results.Add(new LspPinCheck(pin.File, Missing, null));
                continue;
            }

            using FileStream stream = File.OpenRead(pin.File);
            string actual = Convert.ToHexStringLower(SHA256.HashData(stream));
            results.Add(new LspPinCheck(pin.File, pin.Sha256 is null ? Unpinned : string.Equals(pin.Sha256, actual, StringComparison.Ordinal) ? Match : Mismatch, actual));
        }

        return results;
    }

    /// <summary>True only when every pin is known and matches.</summary>
    public static bool AllMatch(IReadOnlyList<LspPinCheck> checks) => checks.Count > 0 && checks.All(c => c.Outcome == Match);
}

/// <summary>The default registry: csharp-ls 0.28.0 and typescript-language-server 5.1.3 (over typescript 5.9.3), plus Roslyn LS as an alternative C# entry.</summary>
public static class LspServerRegistry
{
    public const string CSharpLs = "csharp-ls";
    public const string Roslyn = "roslyn";
    public const string TypeScript = "typescript-language-server";

    /// <summary>Installed pinned files (hashes of the files the spike ran; docs/experiments/lsp-spike.md).</summary>
    public const string CSharpLsDllSha256 = "f941424ca54bc5fbe46db50f6283f3e06cc228696107723a34ec96d33b93c348";
    public const string TypeScriptCliSha256 = "3c2a7818315bd8399e56f461fe7da01c0f8f67a9c66108af0b655605b088dd77";
    public const string TsServerSha256 = "e3ccfeec65ec5c470b8ffc5611878a31182650c7e8a062c38a719f83b523edcb";
    public const string RoslynDllSha256OsxArm64 = "81ebf8507760c031949d5e84ad6fb175354def8e7f0d70b4294fd42e8e3eff85";

    /// <summary>
    /// The defaults for a tools folder laid out as in the spike (<c>tools/lsp/</c>). <paramref name="dotnetPath"/> and <paramref name="nodePath"/> are absolute
    /// paths the composition root resolved once; a server is never found by a bare name.
    /// </summary>
    public static IReadOnlyList<LspServerDefinition> Defaults(string toolsRoot, string dotnetPath, string nodePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(toolsRoot);
        string csharpDll = Path.Combine(toolsRoot, "csharp-ls", ".store", "csharp-ls", "0.28.0", "csharp-ls", "0.28.0", "tools", "net10.0", "any", "CSharpLanguageServer.dll");
        string rid = Rid();
        string roslynDll = Path.Combine(toolsRoot, "roslyn-new", "content", "LanguageServer", rid, "Microsoft.CodeAnalysis.LanguageServer.dll");
        string tsCli = Path.Combine(toolsRoot, "ts", "node_modules", "typescript-language-server", "lib", "cli.mjs");
        string tsServer = Path.Combine(toolsRoot, "ts", "node_modules", "typescript", "lib", "tsserver.js");
        return
        [
            new LspServerDefinition(
                CSharpLs, "csharp", "0.28.0", Path.Combine(toolsRoot, "csharp-ls", OperatingSystem.IsWindows() ? "csharp-ls.exe" : "csharp-ls"), [],
                [new LspPin(csharpDll, CSharpLsDllSha256)], ["--version"],
                "dotnet tool install csharp-ls --version 0.28.0 --tool-path tools/lsp/csharp-ls   (0.29 and later need .NET 11)", Required: true),
            new LspServerDefinition(
                TypeScript, "typescript", "5.1.3 (typescript 5.9.3)", nodePath, [tsCli, "--stdio"],
                [new LspPin(tsCli, TypeScriptCliSha256), new LspPin(tsServer, TsServerSha256)], [tsCli, "--version"],
                "cd tools/lsp/ts && npm install --ignore-scripts --save-exact typescript@5.9.3 typescript-language-server@5.1.3", Required: true),
            new LspServerDefinition(
                Roslyn, "csharp", "5.4.0-2.26179.14", dotnetPath, [roslynDll, "--logLevel", "Information", "--extensionLogDirectory", "{session}/logs", "--stdio"],
                [new LspPin(roslynDll, rid == "osx-arm64" ? RoslynDllSha256OsxArm64 : null)], null,
                "download Microsoft.CodeAnalysis.LanguageServer." + rid + " 5.4.0-2.26179.14 from the azure-public vside vs-impl NuGet feed and unzip it to tools/lsp/roslyn-new   (alternative: no call hierarchy)", Required: false),
        ];
    }

    public static string Rid()
    {
        string arch = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        return OperatingSystem.IsWindows() ? "win-" + arch : OperatingSystem.IsMacOS() ? "osx-" + arch : "linux-" + arch;
    }
}
