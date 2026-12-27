using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Tests;

/// <summary>
/// Shared arrangement for the adversarial rabbit-hole and files-show tests: a private copy of the synthetic viewer snapshot and
/// story, a fake gh behind the process boundary and a runner that returns the three outputs. Nothing starts a real process.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
internal sealed class AuthoringCliFixture : IDisposable
{
    public const string PrHead = "2222222222222222222222222222222222222222";
    public const string OtherSha = "5555555555555555555555555555555555555555";

    private readonly ConfigTestTree _tree = new();
    private readonly string _bin;
    private int _specs;

    public AuthoringCliFixture()
    {
        _bin = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.Root, "bin"));
        File.WriteAllText(Path.Combine(_bin, "gh"), string.Empty);
        Snapshot = Path.Combine(_tree.Root, "raw", "example-org", "example-repo", "42");
        CopyDirectory(RepoPath("fixtures/synthetic/viewer/fixtures/raw/example-org/example-repo/42"), Snapshot);
        Story = _tree.WriteFile(Path.Combine(_tree.Root, "work", "story.json"), File.ReadAllText(RepoPath("fixtures/synthetic/viewer/stories/example-org/example-repo/42/story.json")));
    }

    public string Root => _tree.Root;

    public string Snapshot { get; }

    public string Story { get; }

    public string WorkDirectory => Path.GetDirectoryName(Story)!;

    public void Dispose() => _tree.Dispose();

    public static string RepoPath(string relative)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return Path.Combine(dir.FullName, relative);
            }
        }

        throw new InvalidOperationException("PrTooling.slnx not found.");
    }

    public static string FileJson(string text) => FileJson(Encoding.UTF8.GetBytes(text));

    public static string FileJson(byte[] bytes) =>
        new JsonObject { ["type"] = "file", ["encoding"] = "base64", ["size"] = bytes.Length, ["content"] = Convert.ToBase64String(bytes), ["sha"] = "abc" }.ToJsonString();

    public static FakeProcessRunner Gh(Dictionary<string, string> files) => new(r =>
    {
        string endpoint = r.Arguments[1];
        int start = endpoint.IndexOf("/contents/", StringComparison.Ordinal) + "/contents/".Length;
        string path = Uri.UnescapeDataString(endpoint[start..endpoint.IndexOf("?ref=", StringComparison.Ordinal)]);
        return files.TryGetValue(path, out string? json)
            ? new ProcessResult(ProcessOutcome.Exited, 0, json, string.Empty)
            : new ProcessResult(ProcessOutcome.Exited, 1, string.Empty, "gh: Not Found (HTTP 404)");
    });

    public async Task<(int ExitCode, string Output, string Error)> RunAsync(FakeProcessRunner? runner, params string[] args)
    {
        CliHost host = _tree.Host(runner ?? new FakeProcessRunner(), _tree.Root);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(args, stdout, stderr, n => n == "PATH" ? _bin : null, host);
        return (exitCode, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"));
    }

    public string Spec(string json) => _tree.WriteFile(Path.Combine(WorkDirectory, $"tour{_specs++}.json"), json);

    public string SpecBytes(byte[] bytes)
    {
        string path = Path.Combine(WorkDirectory, $"tour{_specs++}.json");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public string[] Add(string spec, params string[] more) => ["rabbit-hole", "add", "--story", Story, "--snapshot", Snapshot, "--spec", spec, .. more];

    /// <summary>Every file in the work directory other than the story and the specs: what an edit wrote.</summary>
    public string[] Written() => [.. Directory.GetFiles(WorkDirectory).Where(f => !Path.GetFileName(f).StartsWith("tour", StringComparison.Ordinal) && f != Story).Order(StringComparer.Ordinal)];

    public async Task Cache(string path, string text, params string[] repoArgs)
    {
        var gh = new FakeProcessRunner(_ => new ProcessResult(ProcessOutcome.Exited, 0, FileJson(text), string.Empty));
        (int code, _, string error) = await RunAsync(gh, ["files", "fetch", "--snapshot", Snapshot, .. repoArgs, path]);
        Assert.True(code == 0, error);
    }

    /// <summary>Replaces (or adds) an author-visible file of a side and keeps the manifest hash in step, so the snapshot still verifies.</summary>
    public void PutSnapshotFile(string side, string path, byte[] bytes)
    {
        string relative = $"author-visible/files/{side}/{path}";
        string full = Path.Combine(Snapshot, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
        string manifestPath = Path.Combine(Snapshot, "manifest.json");
        JsonNode manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
        JsonArray files = manifest["files"]!.AsArray();
        foreach (JsonNode? existing in files.Where(f => f!["path"]!.GetValue<string>() == relative).ToList())
        {
            files.Remove(existing);
        }

        files.Add(new JsonObject { ["path"] = relative, ["partition"] = "author-visible", ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)) });
        File.WriteAllText(manifestPath, manifest.ToJsonString());
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string directory in Directory.GetDirectories(from))
        {
            CopyDirectory(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
    }
}
