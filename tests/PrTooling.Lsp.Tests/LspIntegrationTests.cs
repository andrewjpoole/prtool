using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PrTooling.Lsp.Tests;

/// <summary>
/// One real-server test per language on the synthetic fixtures (<c>fixtures/synthetic/lsp</c>). Tagged <c>Category=Lsp</c> and skipped unless
/// <c>PRTOOL_LSP_INTEGRATION=1</c> and the pinned server is installed at its configured path under <c>tools/lsp</c> with matching pins, so the default
/// <c>dotnet test</c> stays fast. CI runs them in their own job. They never touch the network and never see untrusted code.
/// </summary>
[Trait("Category", "Lsp")]
public sealed class LspIntegrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Repo()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("PrTooling.slnx not found.");
    }

    private static string DotnetRoot =>
        Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));

    private static string? OnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator).Where(Path.IsPathFullyQualified).Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);

    private static LspServerDefinition Server(string id)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("PRTOOL_LSP_INTEGRATION") == "1", "Set PRTOOL_LSP_INTEGRATION=1 to run the language-server tests.");
        string dotnet = Path.Combine(DotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        string node = OnPath(OperatingSystem.IsWindows() ? "node.exe" : "node") ?? "/node-not-found";
        LspServerDefinition server = LspServerRegistry.Defaults(Path.Combine(Repo(), "tools", "lsp"), dotnet, node).Single(s => s.Id == id);
        Assert.SkipUnless(server.CommandExists && LspPins.AllMatch(LspPins.Check(server)), $"{id} is not installed at its pinned path (tools/lsp).");
        return server;
    }

    private static async Task<LspSession> StartAsync(LspServerDefinition server, string workspace, string[] extraArguments)
    {
        string session = Path.Combine(Path.GetTempPath(), "lsp-it-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(session);
        string path = string.Join(Path.PathSeparator, new[] { Path.GetDirectoryName(server.Command)!, DotnetRoot, "/usr/bin", "/bin" });
        return await LspSession.StartAsync(server, workspace, session, LspEnvironment.Build(session, path, DotnetRoot), extraArguments, new LspSessionOptions(), Ct);
    }

    private static (int Line, int Character) Find(string file, string needle, string token)
    {
        string[] lines = File.ReadAllLines(file);
        int line = Array.FindIndex(lines, l => l.Contains(needle, StringComparison.Ordinal));
        return (line, lines[line].IndexOf(needle, StringComparison.Ordinal) + needle.IndexOf(token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Csharp_ls_resolves_definition_and_the_dependency_injected_implementations_on_the_fixture()
    {
        LspServerDefinition server = Server("csharp-ls");
        string workspace = Path.Combine(Repo(), "fixtures", "synthetic", "lsp", "cs");
        using (var restore = Process.Start(new ProcessStartInfo(Path.Combine(DotnetRoot, "dotnet"), ["restore", "Fixture.sln", "--nologo", "-v", "q"]) { WorkingDirectory = workspace, UseShellExecute = false })!)
        {
            await restore.WaitForExitAsync(Ct);
        }

        await using LspSession session = await StartAsync(server, workspace, ["--solution", Path.Combine(workspace, "Fixture.sln")]);
        string runner = Path.Combine(workspace, "App", "Runner.cs");
        string uri = new Uri(runner).AbsoluteUri;
        await session.Client.DidOpenAsync(uri, "csharp", await File.ReadAllTextAsync(runner, Ct), Ct);
        (int line, int character) = Find(runner, "Runner(IGreeter greeter)", "IGreeter");
        _ = await session.Client.ProbeReadyAsync(new LspProbe(uri, line, character, "Greeting.cs"), TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(1), Ct);
        session.MarkReady();

        (int callLine, int callCharacter) = Find(runner, "greeter.Greet(name)", "Greet");
        IReadOnlyList<LspLocation> implementations = await session.Client.ImplementationAsync(uri, callLine, callCharacter, Ct);

        Assert.Equal(2, implementations.Count);
        Assert.All(implementations, l => Assert.EndsWith("Greeting.cs", l.Uri, StringComparison.Ordinal));
        Assert.True(session.Client.Capabilities!.CallHierarchy);
    }

    [Fact]
    public async Task Typescript_language_server_resolves_definition_and_implementations_on_the_fixture()
    {
        LspServerDefinition server = Server("typescript-language-server");
        string workspace = Path.Combine(Repo(), "fixtures", "synthetic", "lsp", "ts");
        await using LspSession session = await StartAsync(server, workspace, []);
        string runner = Path.Combine(workspace, "src", "runner.ts");
        string uri = new Uri(runner).AbsoluteUri;
        await session.Client.DidOpenAsync(uri, "typescript", await File.ReadAllTextAsync(runner, Ct), Ct);
        (int line, int character) = Find(runner, "private readonly greeter: Greeter", "Greeter");
        _ = await session.Client.ProbeReadyAsync(new LspProbe(uri, line, character, "greeting.ts"), TimeSpan.FromMinutes(1), TimeSpan.FromMilliseconds(500), Ct);
        session.MarkReady();

        (int callLine, int callCharacter) = Find(runner, "this.greeter.greet(name)", "greet(name)");
        IReadOnlyList<LspLocation> implementations = await session.Client.ImplementationAsync(uri, callLine, callCharacter, Ct);

        Assert.Equal(2, implementations.Count);
        Assert.All(implementations, l => Assert.EndsWith("greeting.ts", l.Uri, StringComparison.Ordinal));
    }
}
