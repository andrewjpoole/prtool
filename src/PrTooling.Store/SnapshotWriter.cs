using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PrTooling.Redaction;
using PrTooling.Store.Io;
using PrTooling.Store.Json;
using PrTooling.Store.Partition;
using PrTooling.Store.Projection;

namespace PrTooling.Store;

/// <summary>What <see cref="SnapshotWriter.Write"/> did.</summary>
public sealed record SnapshotWriteResult(
    string SnapshotDirectory,
    ReviewCutoff Cutoff,
    int AuthorVisibleCommits,
    int EvalOnlyCommits,
    BugbotStripOutcome Bugbot);

/// <summary>
/// Writes one snapshot under <c>fixtures/raw/&lt;owner&gt;/&lt;repo&gt;/&lt;n&gt;/</c> (M0-plan WI-06).
/// Used only by <c>prtool fetch</c>.
/// <list type="bullet">
/// <item>Every output is built and checked in memory first; nothing touches the disk for invalid input.</item>
/// <item>GitHub responses are projected onto the snapshot field allowlist (positive projection).</item>
/// <item>Commits are partitioned by the post-review rule into <c>author-visible/commits.json</c>
/// and <c>eval-only/post-review-commits.json</c>.</item>
/// <item>The author-visible PR body has the Bugbot block stripped; <c>eval-only/pr-raw.json</c> keeps it.</item>
/// <item>The snapshot is written into a 0700 staging directory beside its final place and renamed
/// into place only when complete, so a failure leaves no partial snapshot. An existing snapshot is
/// never overwritten (WI-07 owns <c>--force</c>).</item>
/// <item>Directories are 0700 and files 0600 at creation; every write goes through
/// <see cref="SafeDirectory"/> (path rule, no links, canonical-path check).</item>
/// <item>The manifest writes <c>bodyEditedAfterReview: null</c> (unknown; there is no GET source,
/// WI-14 F-1) and <c>emailsDropped: true</c>.</item>
/// </list>
/// Not done here: email replacement in kept text (allowlist rule 5) is WI-07s.
/// </summary>
public static class SnapshotWriter
{
    public static SnapshotWriteResult Write(string rawRoot, SnapshotInput input)
    {
        ArgumentNullException.ThrowIfNull(rawRoot);
        ArgumentNullException.ThrowIfNull(input);
        if (rawRoot.Contains('\0', StringComparison.Ordinal) || !Path.IsPathFullyQualified(rawRoot))
        {
            throw new SnapshotException("refused: the snapshot root must be an absolute path.");
        }

        Built built = Build(input);

        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(rawRoot));
        if (parent is null || !Directory.Exists(parent))
        {
            throw new SnapshotException($"refused: the parent of '{rawRoot}' does not exist.");
        }

        SafeDirectory.CreateOrRequireOwnerOnly(rawRoot);
        SafeDirectory root = SafeDirectory.Open(rawRoot);
        string ownerDirectory = root.Root + "/" + input.PrRef.Owner;
        SafeDirectory.CreateOrRequireOwnerOnly(ownerDirectory);
        string repoDirectory = ownerDirectory + "/" + input.PrRef.Repo;
        SafeDirectory.CreateOrRequireOwnerOnly(repoDirectory);
        string number = input.PrRef.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string final = repoDirectory + "/" + number;
        if (Directory.Exists(final) || File.Exists(final) || new FileInfo(final).LinkTarget is not null)
        {
            throw new SnapshotException($"refused: a snapshot already exists at '{final}'.");
        }

        string stagingName = "." + number + ".partial-" + Guid.NewGuid().ToString("N");
        string stagingPath = repoDirectory + "/" + stagingName;
        SafeDirectory.CreateDirectory(stagingPath);
        try
        {
            SafeDirectory staging = SafeDirectory.Open(stagingPath);
            if (!string.Equals(staging.Root, stagingPath, StringComparison.Ordinal))
            {
                throw new SnapshotException($"refused: the real path of the staging directory is not '{stagingPath}'.");
            }

            foreach ((string relative, byte[] bytes) in built.Files)
            {
                staging.CreateFile(relative, bytes);
            }

            Directory.Move(stagingPath, final);
        }
        catch
        {
            if (Directory.Exists(stagingPath))
            {
                Directory.Delete(stagingPath, recursive: true);
            }

            throw;
        }

        return new SnapshotWriteResult(final, built.Cutoff, built.AuthorVisibleCommits, built.EvalOnlyCommits, built.Bugbot);
    }

    private sealed record Built(
        List<(string Relative, byte[] Bytes)> Files,
        ReviewCutoff Cutoff,
        int AuthorVisibleCommits,
        int EvalOnlyCommits,
        BugbotStripOutcome Bugbot);

    private static Built Build(SnapshotInput input)
    {
        ValueRules.RequirePrRef(input.PrRef);
        ValueRules.Require(input.ToolVersion is not null && ValueRules.ToolVersion().IsMatch(input.ToolVersion), "toolVersion");
        ValueRules.Require(input.RedactionPolicyVersion is not null && ValueRules.PolicyVersion().IsMatch(input.RedactionPolicyVersion), "redactionPolicyVersion");
        RequireDiffSource(input.DiffSource);
        ArgumentNullException.ThrowIfNull(input.Diff);
        ArgumentNullException.ThrowIfNull(input.Files);
        ArgumentNullException.ThrowIfNull(input.Findings);

        var files = new List<(string Relative, string Partition, byte[] Bytes)>();
        IReadOnlyDictionary<string, FieldProjection> lists = SnapshotFieldAllowlist.Files;

        // Pull request: author-visible title and Bugbot-stripped body; eval-only raw.
        using JsonDocument pr = StoreJson.Parse(input.PullRequestJson, "the pull request response");
        if (pr.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new SnapshotException("refused: the pull request response is not an object.");
        }

        string? body = pr.RootElement.TryGetProperty("body", out JsonElement bodyElement)
            ? bodyElement.ValueKind switch
            {
                JsonValueKind.String => bodyElement.GetString(),
                JsonValueKind.Null => null,
                _ => throw new SnapshotException("refused: author-visible/pr.json $.body is not a string."),
            }
            : null;
        BugbotStripOutcome bugbot = BugbotStripOutcome.NoBlock;
        if (body is { } rawBody)
        {
            // An unrecognised marker shape gives a null body: nothing of it is author-visible.
            (body, bugbot) = BugbotBlock.Strip(rawBody);
        }

        var replaceBody = new Dictionary<string, string?>(StringComparer.Ordinal) { ["body"] = body };
        Add(files, SnapshotFieldAllowlist.PrJson, w => lists[SnapshotFieldAllowlist.PrJson].Write(w, pr.RootElement, SnapshotFieldAllowlist.PrJson, replaceBody));
        Add(files, SnapshotFieldAllowlist.PrRawJson, w => lists[SnapshotFieldAllowlist.PrRawJson].Write(w, pr.RootElement, SnapshotFieldAllowlist.PrRawJson));

        // Reviews, inline comments, then the post-review cutoff.
        using JsonDocument reviews = StoreJson.Parse(input.ReviewsJson, "the reviews response");
        using JsonDocument reviewComments = StoreJson.Parse(input.ReviewCommentsJson, "the review comments response");
        using JsonDocument issueComments = StoreJson.Parse(input.IssueCommentsJson, "the issue comments response");
        using JsonDocument commits = StoreJson.Parse(input.CommitsJson, "the commits response");
        RequireArray(reviews, SnapshotFieldAllowlist.ReviewsJson);
        RequireArray(reviewComments, SnapshotFieldAllowlist.ReviewCommentsJson);
        RequireArray(issueComments, SnapshotFieldAllowlist.IssueCommentsJson);
        RequireArray(commits, SnapshotFieldAllowlist.CommitsJson);

        ReviewCutoff cutoff = PostReviewRule.Cutoff(
            reviews.RootElement.EnumerateArray().Select(r => new ReviewTime(Text(r, "state"), Text(r, "submitted_at"))).ToList(),
            reviewComments.RootElement.EnumerateArray().Select(c => Text(c, "created_at")).ToList());

        var authorVisible = new List<JsonElement>();
        var evalOnly = new List<JsonElement>();
        foreach (JsonElement commit in commits.RootElement.EnumerateArray())
        {
            bool isEvalOnly = PostReviewRule.IsEvalOnly(cutoff, Text(commit, "commit", "author", "date"), Text(commit, "commit", "committer", "date"));
            (isEvalOnly ? evalOnly : authorVisible).Add(commit);
        }

        Add(files, SnapshotFieldAllowlist.CommitsJson, w => lists[SnapshotFieldAllowlist.CommitsJson].WriteArray(w, authorVisible, SnapshotFieldAllowlist.CommitsJson));
        Add(files, SnapshotFieldAllowlist.PostReviewCommitsJson, w => lists[SnapshotFieldAllowlist.PostReviewCommitsJson].WriteArray(w, evalOnly, SnapshotFieldAllowlist.PostReviewCommitsJson));
        Add(files, SnapshotFieldAllowlist.ReviewsJson, w => lists[SnapshotFieldAllowlist.ReviewsJson].Write(w, reviews.RootElement, SnapshotFieldAllowlist.ReviewsJson));
        Add(files, SnapshotFieldAllowlist.ReviewCommentsJson, w => lists[SnapshotFieldAllowlist.ReviewCommentsJson].Write(w, reviewComments.RootElement, SnapshotFieldAllowlist.ReviewCommentsJson));
        Add(files, SnapshotFieldAllowlist.IssueCommentsJson, w => lists[SnapshotFieldAllowlist.IssueCommentsJson].Write(w, issueComments.RootElement, SnapshotFieldAllowlist.IssueCommentsJson));

        // Diff and touched files.
        ArgumentNullException.ThrowIfNull(input.Diff.Text);
        ArgumentNullException.ThrowIfNull(input.Diff.ExcludedFiles);
        byte[] diff = Encoding.UTF8.GetBytes(input.Diff.Text);
        files.Add((SnapshotLayout.Diff, SnapshotLayout.AuthorVisible, diff));

        // Keyed on the path alone (redaction-spec §3.8: an excluded file is omitted from both
        // files/base/** and files/head/**), so an exclusion recorded on one side still refuses the
        // same path touched on the other side (Faramir WI-06 B3).
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (ExcludedFile e in input.Diff.ExcludedFiles)
        {
            SecurityFindingsWriter.RequireExcludedFile(e);
            excluded.Add(e.Path);
        }

        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (TouchedFile file in input.Files)
        {
            ArgumentNullException.ThrowIfNull(file);
            ValueRules.Require(ValueRules.IsPath(file.Path), "touched file path");
            string side = ValueRules.SideName(file.Side);
            if (excluded.Contains(file.Path))
            {
                throw new SnapshotException($"refused: {side} {file.Path} is an excluded file and is never stored.");
            }

            string relative = SnapshotLayout.TouchedFile(file.Side, file.Path);
            if (!touched.Add(relative))
            {
                throw new SnapshotException($"refused: {side} {file.Path} is listed twice.");
            }

            files.Add((relative, SnapshotLayout.AuthorVisible, file.Content.ToArray()));
        }

        byte[] findings = SecurityFindingsWriter.Write(input.PrRef, input.RedactionPolicyVersion!, input.ScannedAt, input.Findings, input.Diff.ExcludedFiles);
        files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Relative, b.Relative));
        byte[] manifest = WriteManifest(input, cutoff, diff, files);

        var output = new List<(string, byte[])>(files.Count + 2);
        output.AddRange(files.Select(f => (f.Relative, f.Bytes)));
        output.Add((SnapshotLayout.SecurityFindings, findings));
        output.Add((SnapshotLayout.Manifest, manifest));
        return new Built(output, cutoff, authorVisible.Count, evalOnly.Count, bugbot);
    }

    private static byte[] WriteManifest(SnapshotInput input, ReviewCutoff cutoff, byte[] diff, List<(string Relative, string Partition, byte[] Bytes)> files) =>
        StoreJson.Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("snapshotFormatVersion", SnapshotLayout.SnapshotFormatVersion);
            w.WriteStartObject("prRef");
            w.WriteString("owner", input.PrRef.Owner);
            w.WriteString("repo", input.PrRef.Repo);
            w.WriteNumber("number", input.PrRef.Number);
            w.WriteString("baseSha", input.PrRef.BaseSha);
            w.WriteString("headSha", input.PrRef.HeadSha);
            w.WriteEndObject();
            w.WriteString("diffSha256", Sha256(diff));
            w.WriteString("fetchedAt", StoreJson.FormatTimestamp(input.FetchedAt));
            w.WriteString("toolVersion", input.ToolVersion);
            w.WriteStartObject("diffSource");
            switch (input.DiffSource.Method)
            {
                case DiffMethod.GhPrDiff:
                    w.WriteString("method", "gh-pr-diff");
                    break;
                case DiffMethod.Git:
                    w.WriteString("method", "git");
                    w.WriteString("reason", input.DiffSource.Reason);
                    w.WriteStartObject("gitRecipe");
                    w.WriteStartArray("arguments");
                    foreach (string argument in input.DiffSource.Recipe!.Arguments)
                    {
                        w.WriteStringValue(argument);
                    }

                    w.WriteEndArray();
                    w.WriteString("gitVersion", input.DiffSource.Recipe.GitVersion);
                    w.WriteEndObject();
                    break;
                default:
                    throw new SnapshotException("refused: an unknown diffSource method.");
            }

            w.WriteEndObject();
            w.WriteString("redactionPolicyVersion", input.RedactionPolicyVersion);
            w.WriteBoolean("emailsDropped", true);
            if (cutoff.Kind == ReviewCutoffKind.At && cutoff.T is { } t)
            {
                w.WriteString("firstReviewAt", StoreJson.FormatTimestamp(t));
            }
            else
            {
                w.WriteNull("firstReviewAt");
            }

            // Unknown in M0: the REST pull object has no body-edit time (WI-14 F-1, option 1).
            // Every consumer treats null as edited.
            w.WriteNull("bodyEditedAfterReview");
            w.WriteStartArray("files");
            foreach ((string relative, string partition, byte[] bytes) in files)
            {
                w.WriteStartObject();
                w.WriteString("path", relative);
                w.WriteString("partition", partition);
                w.WriteString("sha256", Sha256(bytes));
                w.WriteEndObject();
            }

            w.WriteEndArray();
            SecurityFindingsWriter.WriteExcludedFiles(w, input.Diff.ExcludedFiles);
            w.WriteEndObject();
        });

    private static void RequireDiffSource(DiffSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        switch (source.Method)
        {
            case DiffMethod.GhPrDiff:
                ValueRules.Require(source.Reason is null && source.Recipe is null, "diffSource (gh-pr-diff carries no reason or recipe)");
                break;
            case DiffMethod.Git:
                ValueRules.Require(source.Reason is not null && ValueRules.Reason().IsMatch(source.Reason), "diffSource.reason");
                ValueRules.Require(source.Recipe is not null, "diffSource.gitRecipe");
                ValueRules.Require(source.Recipe!.Arguments is { Count: > 0 } && source.Recipe.Arguments.All(ValueRules.IsGitArgument), "diffSource.gitRecipe.arguments");
                ValueRules.Require(source.Recipe.GitVersion is not null && ValueRules.GitVersion().IsMatch(source.Recipe.GitVersion), "diffSource.gitRecipe.gitVersion");
                break;
            default:
                throw new SnapshotException("refused: an unknown diffSource method.");
        }
    }

    private static void Add(List<(string, string, byte[])> files, string relative, Action<Utf8JsonWriter> write)
    {
        string partition = relative.StartsWith(SnapshotLayout.AuthorVisible + "/", StringComparison.Ordinal)
            ? SnapshotLayout.AuthorVisible
            : SnapshotLayout.EvalOnly;
        files.Add((relative, partition, StoreJson.Write(write)));
    }

    private static void RequireArray(JsonDocument document, string file)
    {
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new SnapshotException($"refused: the response for {file} is not an array.");
        }
    }

    /// <summary>
    /// The string at a path, null when a step is missing or null, and the empty string (which no
    /// timestamp rule accepts) when a value has an unexpected kind, so the caller fails closed.
    /// </summary>
    private static string? Text(JsonElement element, params string[] path)
    {
        JsonElement current = element;
        foreach (string step in path)
        {
            if (current.ValueKind != JsonValueKind.Object)
            {
                return current.ValueKind == JsonValueKind.Null ? null : string.Empty;
            }

            if (!current.TryGetProperty(step, out current))
            {
                return null;
            }
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Null => null,
            _ => string.Empty,
        };
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
