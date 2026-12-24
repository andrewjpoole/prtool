using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PrTooling.Core.Diff;
using PrTooling.Core.Model;
using PrTooling.GitHub;
using PrTooling.GitHub.Git;
using PrTooling.Store;

namespace PrTooling.Cli.Fetch;

/// <summary>
/// The fetch itself (M0-plan WI-07). Every GitHub read goes through the WI-05 gh wrapper and the
/// git fallback through the read-only git wrapper. Fail closed: any incomplete read stops the fetch
/// before a byte is written (RA-3).
/// </summary>
internal sealed partial class PrFetcher(CliHost host, GhClient gh, IReadOnlyList<RepositoryName> allowed, string? gitPath, TextWriter error)
{
    private const int PerPage = 100;

    public async Task<FetchOutcome> RunAsync(PullRequestRef reference, bool force, CancellationToken cancellationToken, DiffVia diffVia = DiffVia.Auto)
    {
        RepositoryName repository = reference.Repository;
        string n = reference.Number.ToString(CultureInfo.InvariantCulture);
        SnapshotRoots roots = SnapshotRoots.Resolve(host);

        // 1. The pull request: head, base, counts.
        Progress($"fetching {reference} (pull request details)");
        string prText = await gh.ApiGetAsync(repository, "/pulls/" + n, cancellationToken).ConfigureAwait(false);
        (string headSha, string baseTip, int commitCount, int changedFiles) = ReadPull(prText);

        // 2. Idempotency: a snapshot of this head is left alone unless --force.
        string snapshotDirectory = Path.Join(roots.RawRoot, repository.Owner, repository.Repo, n);
        bool exists = Directory.Exists(snapshotDirectory);
        if (exists && !force)
        {
            PrRef existing;
            try
            {
                existing = AuthorVisibleSnapshot.Open(snapshotDirectory).PrRef;
            }
            catch (SnapshotException)
            {
                throw FetchFailure.Incomplete($"the existing snapshot at {snapshotDirectory} cannot be read; run again with --force to replace it.");
            }

            if (string.Equals(existing.HeadSha, headSha, StringComparison.Ordinal))
            {
                return new FetchOutcome(true, $"ok: {reference} is already fetched at its current head ({snapshotDirectory}); nothing to do. Use --force to refetch.");
            }

            throw FetchFailure.Incomplete($"the snapshot at {snapshotDirectory} is for an older head; run again with --force to replace it.");
        }

        // 3. Merge base.
        Progress("finding the merge base");
        string compareText = await gh.ApiGetAsync(repository, $"/compare/{baseTip}...{headSha}?per_page=1", cancellationToken).ConfigureAwait(false);
        string mergeBase = ReadMergeBase(compareText);

        // 4. Lists. The commits count is checked here (F-2) and again by the writer.
        Progress("reading commits, reviews and comments");
        (byte[] commits, int fetchedCommits) = await ListAsync(repository, $"/pulls/{n}/commits?per_page={PerPage}", cancellationToken).ConfigureAwait(false);
        if (commitCount > fetchedCommits)
        {
            throw FetchFailure.Incomplete($"the pull request has {commitCount} commits but only {fetchedCommits} could be fetched (GitHub returns at most 250); nothing was written.");
        }

        byte[] reviews = (await ListAsync(repository, $"/pulls/{n}/reviews?per_page={PerPage}", cancellationToken).ConfigureAwait(false)).Bytes;
        byte[] reviewComments = (await ListAsync(repository, $"/pulls/{n}/comments?per_page={PerPage}", cancellationToken).ConfigureAwait(false)).Bytes;
        byte[] issueComments = (await ListAsync(repository, $"/issues/{n}/comments?per_page={PerPage}", cancellationToken).ConfigureAwait(false)).Bytes;

        // 5. The diff: gh first; the git fallback when it is refused, truncated or does not parse.
        Progress($"reading the diff ({changedFiles} files expected)");
        (string diffText, DiffSource source, ITouchedFileSource files) = await GetDiffAsync(roots, reference, mergeBase, headSha, changedFiles, diffVia, cancellationToken).ConfigureAwait(false);

        // 6. File exclusions: key material, .pem/.crt and binary files keep their diff shape but not their content.
        DiffParseResult parsed = DiffParser.Parse(Encoding.UTF8.GetBytes(diffText));
        if (!parsed.Succeeded)
        {
            throw FetchFailure.Incomplete("the diff could not be parsed; nothing was written.");
        }

        ExcludedDiff excludedDiff = FileExclusions.Apply(diffText, parsed.Diff!);
        var excluded = new HashSet<string>(excludedDiff.ExcludedFiles.Select(e => e.Path), StringComparer.Ordinal);

        // 7. Touched files at base and head, excluded files omitted.
        var touched = new List<TouchedFile>();
        int notStored = 0;
        int done = 0;
        int total = parsed.Diff!.Files.Count;
        Progress($"reading touched files at base and head ({total} files in the diff)");
        foreach (DiffFileEntry entry in parsed.Diff!.Files)
        {
            done++;
            if (done % 25 == 0)
            {
                Progress($"  touched files: {done}/{total}");
            }

            if (entry.Status == DiffFileStatus.Binary)
            {
                continue;
            }

            foreach ((bool head, string path) in Sides(entry))
            {
                if (excluded.Contains(path))
                {
                    continue;
                }

                byte[]? content = await files.TryReadAsync(head, path, cancellationToken).ConfigureAwait(false);
                if (content is null || Array.IndexOf(content, (byte)0) >= 0)
                {
                    notStored++;
                    continue;
                }

                touched.Add(new TouchedFile(head ? Side.Head : Side.Base, path, content));
            }
        }

        if (notStored > 0)
        {
            error.WriteLine($"note: {notStored} touched path(s) were not stored (submodule, not a blob, or binary content).");
        }

        Progress("checking the head did not move, then writing the snapshot");

        // 8. The head must not have moved while the fetch ran; otherwise the lists, diff and files may mix two heads.
        string recheckText = await gh.ApiGetAsync(repository, "/pulls/" + n, cancellationToken).ConfigureAwait(false);
        string headAtEnd = ReadPull(recheckText).Head;
        if (!string.Equals(headAtEnd, headSha, StringComparison.Ordinal))
        {
            throw FetchFailure.Incomplete($"the pull request head moved from {headSha} to {headAtEnd} while it was being fetched; nothing was written; run the fetch again.");
        }

        var input = new SnapshotInput
        {
            PrRef = new PrRef { Owner = repository.Owner, Repo = repository.Repo, Number = reference.Number, BaseSha = mergeBase, HeadSha = headSha },
            FetchedAt = host.Clock.GetUtcNow(),
            ToolVersion = CliApp.Version,
            DiffSource = source,
            PullRequestJson = Encoding.UTF8.GetBytes(prText),
            CommitsJson = commits,
            ReviewsJson = reviews,
            ReviewCommentsJson = reviewComments,
            IssueCommentsJson = issueComments,
            Diff = excludedDiff,
            Files = touched,
        };

        SnapshotWriteResult written = SnapshotWriter.Write(roots.RawRoot, input, replaceExisting: exists);
        string method = source.Method == DiffMethod.Git ? "git" : "gh";
        return new FetchOutcome(false, $"ok: wrote {written.SnapshotDirectory} (diff via {method}, {parsed.Diff.Files.Count} files, {excludedDiff.ExcludedFiles.Count} excluded entries, {touched.Count} touched files stored).");
    }

    /// <summary>One content-free status line on stderr (counts and step names only), so a long fetch is visibly alive.</summary>
    private void Progress(string message) => error.WriteLine("prtool: " + message);

    private async Task<(string Diff, DiffSource Source, ITouchedFileSource Files)> GetDiffAsync(
        SnapshotRoots roots, PullRequestRef reference, string mergeBase, string headSha, int changedFiles, DiffVia diffVia, CancellationToken cancellationToken)
    {
        var ghFiles = new GhTouchedFileSource(gh, reference.Repository, mergeBase, headSha);
        string reason;
        if (diffVia == DiffVia.Git)
        {
            reason = "requested";
            error.WriteLine("note: --diff-via git; using the read-only git method (two commits, depth 1).");
        }
        else
        {
            try
            {
                string diff = await gh.PrDiffAsync(reference, cancellationToken).ConfigureAwait(false);
                DiffParseResult result = DiffParser.Parse(Encoding.UTF8.GetBytes(diff));
                if (result.Succeeded && result.Diff!.Files.Count == changedFiles)
                {
                    return (diff, DiffSource.GhPrDiff, ghFiles);
                }

                reason = "truncated";
            }
            catch (GhException ex) when (ex.Kind is GhFailureKind.Failed or GhFailureKind.OutputTooLarge)
            {
                reason = "refused";
            }

            if (diffVia == DiffVia.Gh)
            {
                throw FetchFailure.Incomplete($"gh pr diff was {reason} and --diff-via gh forbids the git fallback; nothing was written.");
            }

            error.WriteLine($"note: gh pr diff was {reason}; using the read-only git fallback (two commits, depth 1).");
        }

        string gitRoot = roots.PrepareGitRoot(roots.CanonicalRoot);
        string repoDirectory = Path.Join(gitRoot, reference.Repository.Owner, reference.Repository.Repo);
        string hooks = Path.Join(gitRoot, ".empty-hooks");
        string template = Path.Join(gitRoot, ".empty-template");
        foreach (string directory in new[] { Path.Join(gitRoot, reference.Repository.Owner), repoDirectory, hooks, template })
        {
            SnapshotRoots.CreateOwnerOnly(directory);
        }

        foreach (string directory in new[] { repoDirectory, hooks, template })
        {
            string? real = PurgeCommand.RealPath(directory);
            if (!string.Equals(real, directory, StringComparison.Ordinal))
            {
                throw FetchFailure.Usage($"refused: {directory} resolves to {real ?? "(unreadable)"}; the git fallback stays inside .prtool/git.");
            }
        }

        var session = new GitSession(reference.Repository, mergeBase, headSha, repoDirectory, hooks, template);
        var git = new GitClient(host.ProcessRunner, new GitOptions(gitPath, allowed), new InterimStderrRedactor());
        string version = await git.VersionAsync(cancellationToken).ConfigureAwait(false);
        await git.InitBareAsync(session, cancellationToken).ConfigureAwait(false);
        Progress("git fallback: fetching the merge base and head commits (can take minutes on a large repository)");
        await git.FetchAsync(session, cancellationToken).ConfigureAwait(false);
        Progress("git fallback: computing the diff locally");
        string gitDiff = await git.DiffAsync(session, cancellationToken).ConfigureAwait(false);

        DiffParseResult parsed = DiffParser.Parse(Encoding.UTF8.GetBytes(gitDiff));
        if (!parsed.Succeeded || parsed.Diff!.Files.Count != changedFiles)
        {
            throw FetchFailure.Incomplete("the git fallback diff does not match the pull request's changed file count; nothing was written.");
        }

        var recipe = new GitRecipe(GitArgumentPolicy.DiffRecipe, version);
        return (gitDiff, DiffSource.Git(reason, recipe), new GitTouchedFileSource(git, session));
    }

    private async Task<(byte[] Bytes, int Count)> ListAsync(RepositoryName repository, string relativePath, CancellationToken cancellationToken)
    {
        IReadOnlyList<JsonElement> items = await gh.ApiGetAllPagesAsync(repository, relativePath, cancellationToken).ConfigureAwait(false);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (JsonElement item in items)
            {
                item.WriteTo(writer);
            }

            writer.WriteEndArray();
        }

        return (stream.ToArray(), items.Count);
    }

    private static IEnumerable<(bool Head, string Path)> Sides(DiffFileEntry entry)
    {
        if (entry.OldPath != DiffRefs.DevNull && entry.Status != DiffFileStatus.Added)
        {
            yield return (false, entry.OldPath);
        }

        if (entry.NewPath != DiffRefs.DevNull && entry.Status != DiffFileStatus.Deleted)
        {
            yield return (true, entry.NewPath);
        }
    }

    private static (string Head, string BaseTip, int Commits, int ChangedFiles) ReadPull(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            JsonElement root = document.RootElement;
            string head = root.GetProperty("head").GetProperty("sha").GetString()!;
            string baseTip = root.GetProperty("base").GetProperty("sha").GetString()!;
            int commits = root.GetProperty("commits").GetInt32();
            int changed = root.GetProperty("changed_files").GetInt32();
            if (!Sha().IsMatch(head) || !Sha().IsMatch(baseTip) || commits < 0 || changed < 0)
            {
                throw new JsonException();
            }

            return (head, baseTip, commits, changed);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw FetchFailure.Incomplete("the pull request response from GitHub could not be read; nothing was written.");
        }
    }

    private static string ReadMergeBase(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            string sha = document.RootElement.GetProperty("merge_base_commit").GetProperty("sha").GetString()!;
            return Sha().IsMatch(sha) ? sha : throw new JsonException();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw FetchFailure.Incomplete("the compare response from GitHub has no readable merge base; nothing was written.");
        }
    }

    [GeneratedRegex(@"\A[0-9a-f]{40}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Sha();
}
