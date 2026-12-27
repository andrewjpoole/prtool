using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using PrTooling.Cli.Authoring;
using PrTooling.Core.Model;
using PrTooling.GitHub;
using PrTooling.GitHub.Processes;
using PrTooling.Store;

namespace PrTooling.Cli.Files;

/// <summary>
/// <c>prtool files fetch --snapshot &lt;dir&gt; [--repo owner/name [--ref &lt;sha&gt;]] &lt;path&gt;...</c> and
/// <c>prtool files list --snapshot &lt;dir&gt;</c> (and <see cref="FilesShowCommand"/>): context files, the files a rabbit-hole trail visits that the PR did
/// not change (docs/design/rabbit-holes.md "Context files").
/// <list type="bullet">
/// <item>Default repository: the PR's, at the manifest's <c>headSha</c>. Another repository with no <c>--ref</c>: its
/// default-branch head is resolved ONCE per run (<c>gh api repos/o/r/commits/HEAD</c> with the sha media type) and printed,
/// so the author can put it in an anchor's <c>source</c>; use <c>--ref</c> to repeat a run without a gh call for cached files.</item>
/// <item>Any repository the signed-in gh user can read: the two gh shapes (<see cref="GhContextRead"/>) are exempt from
/// the repository allowlist and nothing else is. The gh client here is allowlisted to the PR's repository only, so every
/// other call shape stays refused.</item>
/// <item>Cached under the snapshot's <c>context/</c> partition by <see cref="ContextFiles"/>: text only, 1 MB per file,
/// 200 files and 20 MB per snapshot. A file that is already cached is verified and not fetched again.</item>
/// <item>Fetched code is untrusted text: nothing here prints file content.</item>
/// </list>
/// Exit codes: 0 every path fetched or already cached, 1 some path refused (reasons on stderr, per path), 2 usage,
/// a refused snapshot or gh not installed.
/// </summary>
internal static partial class FilesCommand
{
    public const string Name = "files";
    public const string FetchName = "fetch";
    public const string ListName = "list";
    public const int RefusedExitCode = 1;
    public const int UsageExitCode = 2;

    public static Command Create(CliHost host, Func<string, string?> getEnvironmentVariable)
    {
        var fetchSnapshot = new Option<string?>("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>)." };
        var repo = new Option<string?>("--repo") { Description = "owner/name of another repository (any repository the signed-in gh user can read). Default: the PR's repository at its head." };
        var reference = new Option<string?>("--ref") { Description = "Full commit sha (40 or 64 lower-case hex) of --repo to read. Without it the default-branch head is resolved once and printed." };
        var paths = new Argument<string[]>("path") { Description = "Repository-relative file paths to fetch.", Arity = ArgumentArity.OneOrMore };
        var fetch = new Command(FetchName, "Fetch files the PR did not change into the snapshot's context cache. Exit 0 ok, 1 some refused, 2 usage.");
        fetch.Options.Add(fetchSnapshot);
        fetch.Options.Add(repo);
        fetch.Options.Add(reference);
        fetch.Arguments.Add(paths);
        fetch.SetAction((parseResult, cancellationToken) => RunFetchAsync(
            host,
            getEnvironmentVariable,
            parseResult.GetValue(fetchSnapshot),
            parseResult.GetValue(repo),
            parseResult.GetValue(reference),
            parseResult.GetValue(paths) ?? [],
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error,
            cancellationToken));

        var listSnapshot = new Option<string?>("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>)." };
        var list = new Command(ListName, "List the cached context files: repository, sha, path, size. Exit 0 ok, 2 usage or refused snapshot.");
        list.Options.Add(listSnapshot);
        list.SetAction(parseResult => RunList(host, parseResult.GetValue(listSnapshot), parseResult.InvocationConfiguration.Output, parseResult.InvocationConfiguration.Error));

        var command = new Command(Name, "Context files: files the PR did not change, fetched on demand for rabbit-hole trails.");
        command.Subcommands.Add(fetch);
        command.Subcommands.Add(list);
        command.Subcommands.Add(FilesShowCommand.Create(host));
        return command;
    }

    internal static int RunList(CliHost host, string? snapshot, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(snapshot))
        {
            error.WriteLine("error: --snapshot <dir> is required.");
            error.WriteLine("usage: prtool files list --snapshot <dir>");
            return UsageExitCode;
        }

        try
        {
            _ = AuthoringInput.OpenReader(host, snapshot);
            IReadOnlyList<ContextFileEntry> entries = ContextFiles.Open(Absolute(host, snapshot)).List();
            foreach (ContextFileEntry e in entries)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{e.Owner}/{e.Repo}\t{e.Sha}\t{e.Path}\t{e.Size}"));
            }

            if (entries.Count == 0)
            {
                error.WriteLine("note: no context files are cached for this snapshot.");
            }

            return 0;
        }
        catch (AuthoringInputException ex)
        {
            error.WriteLine(Echo(ex.Message));
            return UsageExitCode;
        }
        catch (Exception ex) when (ex is SnapshotException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            error.WriteLine($"error: {ex.GetType().Name} at {Echo(snapshot)}{AuthoringInput.Hint}");
            return UsageExitCode;
        }
    }

    internal static async Task<int> RunFetchAsync(
        CliHost host,
        Func<string, string?> getEnvironmentVariable,
        string? snapshot,
        string? repoValue,
        string? refValue,
        IReadOnlyList<string> paths,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(snapshot) || paths.Count == 0)
        {
            return Usage(error, "--snapshot <dir> and at least one path are required.");
        }

        if (refValue is not null && repoValue is null)
        {
            return Usage(error, "--ref needs --repo (for the PR's own repository the head commit is always used).");
        }

        if (refValue is not null && !FullShaPattern().IsMatch(refValue))
        {
            return Usage(error, "--ref must be a full commit sha (40 or 64 lower-case hex characters); a branch or tag name is not accepted.");
        }

        RepositoryName? other = null;
        if (repoValue is not null && !RepositoryName.TryParse(repoValue, out other))
        {
            return Usage(error, "--repo must be owner/name.");
        }

        PrRef prRef;
        ContextFiles cache;
        try
        {
            prRef = AuthoringInput.OpenReader(host, snapshot).PrRef;
            cache = ContextFiles.Open(Absolute(host, snapshot));
        }
        catch (AuthoringInputException ex)
        {
            error.WriteLine(Echo(ex.Message));
            return UsageExitCode;
        }
        catch (Exception ex) when (ex is SnapshotException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            error.WriteLine($"error: {ex.GetType().Name} at {Echo(snapshot)}{AuthoringInput.Hint}");
            return UsageExitCode;
        }

        _ = RepositoryName.TryParse($"{prRef.Owner}/{prRef.Repo}", out RepositoryName? prRepository);
        RepositoryName target = other ?? prRepository!;
        bool sameRepository = target.Equals(prRepository);

        using Activity? activity = CliTelemetry.Source.StartActivity("prtool.files.fetch");
        // gh may read any repository for the two exempt shapes; every other call stays on this one-repository allowlist.
        var gh = new GhClient(host.ProcessRunner, new GhOptions(ExecutableResolver.Resolve("gh", getEnvironmentVariable("PATH")), [prRepository!]), new InterimStderrRedactor());

        string sha;
        if (sameRepository && refValue is null)
        {
            sha = prRef.HeadSha;
        }
        else if (refValue is not null)
        {
            sha = refValue;
        }
        else
        {
            try
            {
                string head = (await gh.DefaultBranchHeadAsync(target, cancellationToken).ConfigureAwait(false)).Trim();
                if (!FullShaPattern().IsMatch(head))
                {
                    error.WriteLine($"error: could not resolve the default-branch head of {target}: the response is not a commit sha.");
                    return RefusedExitCode;
                }

                sha = head;
                error.WriteLine($"note: {target} default branch head resolved once to {sha}; pass --ref {sha} to read the same commit again.");
            }
            catch (GhException ex)
            {
                error.WriteLine($"error: could not resolve the default-branch head of {target}: {Echo(ex.Message)}");
                return ex.Kind == GhFailureKind.NotInstalled ? UsageExitCode : RefusedExitCode;
            }
        }

        int refused = 0;
        foreach (string path in paths)
        {
            using Activity? file = CliTelemetry.Source.StartActivity("prtool.files.fetch.file");
            file?.SetTag("prtool.files.repo", target.ToString());
            file?.SetTag("prtool.files.ref", sha);
            file?.SetTag("prtool.files.path_length", path.Length);

            FileResult result;
            try
            {
                result = await FetchOneAsync(gh, cache, target, sha, path, host.Clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            }
            catch (SnapshotException ex)
            {
                file?.SetTag("prtool.files.outcome", "integrity");
                error.WriteLine("error: " + Echo(ex.Message));
                error.WriteLine("error: stopped; the context cache is not trusted. Remove the named file or run prtool purge.");
                return RefusedExitCode;
            }

            file?.SetTag("prtool.files.bytes", result.Bytes);
            file?.SetTag("prtool.files.outcome", result.Outcome);
            if (result.Fatal is not null)
            {
                error.WriteLine("error: " + Echo(result.Fatal));
                return UsageExitCode;
            }

            if (result.Refusal is not null)
            {
                refused++;
                error.WriteLine($"refused: {Echo(path)}: {Echo(result.Refusal)}");
            }
            else
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{result.Outcome}\t{target.ToString().ToLowerInvariant()}@{sha}\t{Echo(path)}\t{result.Bytes}"));
            }
        }

        if (!sameRepository)
        {
            output.WriteLine($"source: {{ \"owner\": \"{target.Owner}\", \"repo\": \"{target.Repo}\", \"sha\": \"{sha}\" }}");
            error.WriteLine($"note: to repeat exactly: prtool files fetch --snapshot {Echo(Absolute(host, snapshot))} --repo {target} --ref {sha} {string.Join(' ', paths.Select(Echo))}");
        }

        activity?.SetTag("prtool.files.refused", refused);
        return refused == 0 ? 0 : RefusedExitCode;
    }

    private sealed record FileResult(string Outcome, long Bytes, string? Refusal = null, string? Fatal = null);

    private static async Task<FileResult> FetchOneAsync(
        GhClient gh,
        ContextFiles cache,
        RepositoryName repository,
        string sha,
        string path,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string? pathReason = ContextPath.Check(path);
        if (pathReason is not null)
        {
            return new FileResult("refused-path", 0, pathReason);
        }

        byte[]? cached = cache.TryRead(repository.Owner, repository.Repo, sha, path);
        if (cached is not null)
        {
            return new FileResult("cached", cached.Length);
        }

        string json;
        try
        {
            json = await gh.ContentsObjectAsync(repository, path, sha, cancellationToken).ConfigureAwait(false);
        }
        catch (GhException ex) when (ex.Kind == GhFailureKind.NotInstalled)
        {
            return new FileResult("failed", 0, Fatal: ex.Message);
        }
        catch (GhException ex)
        {
            return new FileResult("failed", 0, ex.Message);
        }

        if (!ContextFileResponse.TryDecode(json, out byte[] bytes, out string reason))
        {
            return new FileResult("refused-content", 0, reason);
        }

        ContextAddResult added = cache.Add(repository.Owner, repository.Repo, sha, path, bytes, now);
        return added.Outcome switch
        {
            ContextAddOutcome.Added => new FileResult("fetched", bytes.Length),
            ContextAddOutcome.AlreadyCached => new FileResult("cached", bytes.Length),
            _ => new FileResult("refused-content", 0, added.Reason),
        };
    }

    /// <summary>
    /// The one helper for every echo of a path or message: control and bidirectional characters become U+FFFD and
    /// line breaks become a visible escape, so untrusted text can never start a stderr or stdout line of its own.
    /// </summary>
    internal static string Echo(string text) =>
        ShowCommand.Clean(text)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace('\u2028', '\uFFFD')
            .Replace('\u2029', '\uFFFD')
            .Replace('\u0085', '\uFFFD');

    private static int Usage(TextWriter error, string message)
    {
        error.WriteLine("error: " + message);
        error.WriteLine("usage: prtool files fetch --snapshot <dir> [--repo owner/name [--ref <sha>]] <path>...");
        return UsageExitCode;
    }

    internal static string Absolute(CliHost host, string path) =>
        Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(path, host.CurrentDirectory());

    [GeneratedRegex(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant)]
    internal static partial Regex FullShaPattern();
}
