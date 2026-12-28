using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Cli.Authoring;
using PrTooling.Cli.Files;
using PrTooling.Core.Json;
using PrTooling.Core.Model;
using PrTooling.Store;

namespace PrTooling.Cli.Stories;

/// <summary>
/// <c>prtool rabbit-hole add|remove|list</c>: agent-made trails (docs/design/rabbit-holes.md). A rabbit hole is a schema
/// <c>tour</c>; <c>add</c> and <c>remove</c> build one <c>addTour</c>/<c>removeTour</c> operation and call
/// <see cref="StoryEditCommand.Execute"/>, so there is a single validated edit path: the story is validated before and after
/// against the snapshot (context-file lookup included), a NEW <c>&lt;story&gt;.edit-N.json</c> is written and nothing is overwritten.
/// <c>add</c> never fetches: a stop in a file that is not cached is a refusal with a hint to run <c>prtool files fetch</c>.
/// <c>list</c> is read-only and needs no snapshot. Exit codes as <c>story edit</c>: 0 ok, 1 refused or invalid
/// (violations on stdout), 2 usage or I/O error.
/// </summary>
internal static class RabbitHoleCommand
{
    public const string Name = "rabbit-hole";
    public const string AddName = "add";
    public const string RemoveName = "remove";
    public const string ListName = "list";
    public const int InvalidExitCode = 1;
    public const int UsageExitCode = 2;
    internal const long MaxSpecBytes = 256 * 1024;

    public static Command Create(CliHost host)
    {
        Option<string?> Story() => new("--story") { Description = "PrStory JSON file (not modified)." };
        Option<string?> Snapshot() => new("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>)." };
        Option<string?> Out() => new("--out") { Description = "New story file to write; must not exist. Default: <story>.edit-N.json." };

        var addStory = Story();
        var addSnapshot = Snapshot();
        var spec = new Option<string?>("--spec") { Description = "JSON file holding ONE tour object (schema 1.2), at most 256 KB." };
        var addOut = Out();
        var add = new Command(AddName, "Add a rabbit hole (tour) to a valid story and write a new, validated story. Never fetches: cache context files first with prtool files fetch. Exit 0 written, 1 refused or not valid, 2 usage or I/O error.");
        add.Options.Add(addStory);
        add.Options.Add(addSnapshot);
        add.Options.Add(spec);
        add.Options.Add(addOut);
        add.SetAction(parseResult => RunAdd(
            host,
            parseResult.GetValue(addStory),
            parseResult.GetValue(addSnapshot),
            parseResult.GetValue(spec),
            parseResult.GetValue(addOut),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error));

        var removeStory = Story();
        var removeSnapshot = Snapshot();
        var id = new Option<string?>("--id") { Description = "Id of the rabbit hole (tour) to remove." };
        var removeOut = Out();
        var remove = new Command(RemoveName, "Remove a rabbit hole (tour) from a valid story and write a new, validated story. Exit 0 written, 1 refused or not valid, 2 usage or I/O error.");
        remove.Options.Add(removeStory);
        remove.Options.Add(removeSnapshot);
        remove.Options.Add(id);
        remove.Options.Add(removeOut);
        remove.SetAction(parseResult => RunRemove(
            host,
            parseResult.GetValue(removeStory),
            parseResult.GetValue(removeSnapshot),
            parseResult.GetValue(id),
            parseResult.GetValue(removeOut),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error));

        var listStory = Story();
        var json = new Option<bool>("--json") { Description = "Machine-readable output." };
        var list = new Command(ListName, "List the rabbit holes (tours) of a story: id, title, group, steps, max depth. Read-only, no snapshot needed. Exit 0 ok, 1 story not readable as a PrStory, 2 usage or I/O error.");
        list.Options.Add(listStory);
        list.Options.Add(json);
        list.SetAction(parseResult => RunList(host, parseResult.GetValue(listStory), parseResult.GetValue(json), parseResult.InvocationConfiguration.Output, parseResult.InvocationConfiguration.Error));

        var command = new Command(Name, "Agent-made rabbit holes: trails through code with a way back up. Stored as tours in the story file.");
        command.Subcommands.Add(add);
        command.Subcommands.Add(remove);
        command.Subcommands.Add(list);
        return command;
    }

    internal static int RunAdd(CliHost host, string? story, string? snapshot, string? specArgument, string? outArgument, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(story) || string.IsNullOrEmpty(snapshot) || string.IsNullOrEmpty(specArgument))
        {
            return Usage(error, "--story <file>, --snapshot <dir> and --spec <file> are required.", "prtool rabbit-hole add --story <file> --snapshot <dir> --spec <tour.json> [--out <file>]");
        }

        if (OperatingSystem.IsWindows())
        {
            return Usage(error, "rabbit-hole supports macOS and Linux only (owner-only file modes).", null);
        }

        try
        {
            byte[]? specBytes = UserFile.TryRead(Absolute(host, specArgument), MaxSpecBytes);
            if (specBytes is null)
            {
                return Usage(error, "the spec file is not a readable regular file within the size cap (256 KB).", null);
            }

            JsonNode? tour;
            try
            {
                tour = JsonNode.Parse(specBytes, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
            }
            catch (JsonException)
            {
                return Usage(error, "the spec file is not valid JSON.", null);
            }

            if (tour is not JsonObject)
            {
                return Usage(error, "the spec file must hold ONE tour object.", null);
            }

            var operations = new JsonArray(new JsonObject { ["op"] = "addTour", ["tour"] = tour });
            return Edit(host, story, snapshot, operations, outArgument, output, error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or SnapshotException or AuthoringInputException)
        {
            return Usage(error, $"{ex.GetType().Name} adding the rabbit hole.", null);
        }
    }

    internal static int RunRemove(CliHost host, string? story, string? snapshot, string? id, string? outArgument, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(story) || string.IsNullOrEmpty(snapshot) || string.IsNullOrEmpty(id))
        {
            return Usage(error, "--story <file>, --snapshot <dir> and --id <tour> are required.", "prtool rabbit-hole remove --story <file> --snapshot <dir> --id <tour> [--out <file>]");
        }

        if (OperatingSystem.IsWindows())
        {
            return Usage(error, "rabbit-hole supports macOS and Linux only (owner-only file modes).", null);
        }

        try
        {
            var operations = new JsonArray(new JsonObject { ["op"] = "removeTour", ["id"] = id });
            return Edit(host, story, snapshot, operations, outArgument, output, error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or SnapshotException or AuthoringInputException)
        {
            return Usage(error, $"{ex.GetType().Name} removing the rabbit hole.", null);
        }
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static int Edit(CliHost host, string story, string snapshot, JsonNode operations, string? outArgument, TextWriter output, TextWriter error)
    {
        StoryEditCommand.Outcome outcome = StoryEditCommand.Execute(host, Absolute(host, story), Absolute(host, snapshot), operations, outArgument is null ? null : Absolute(host, outArgument));
        foreach (string violation in outcome.Violations)
        {
            output.WriteLine(violation);
        }

        if (outcome.Error is not null)
        {
            error.WriteLine(outcome.Error);
            return outcome.ExitCode;
        }

        output.WriteLine(outcome.Target);
        error.WriteLine(outcome.Note);
        return 0;
    }

    internal static int RunList(CliHost host, string? story, bool asJson, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(story))
        {
            return Usage(error, "--story <file> is required.", "prtool rabbit-hole list --story <file> [--json]");
        }

        try
        {
            byte[]? storyBytes = UserFile.TryRead(Absolute(host, story), ValidateCommand.MaxDocumentBytes);
            if (storyBytes is null)
            {
                return Usage(error, "the story is not a readable regular file within the size cap.", null);
            }

            PrStory parsed;
            try
            {
                parsed = PrToolJson.ReadPrStory(storyBytes);
            }
            catch (JsonException)
            {
                error.WriteLine("error: the story does not parse as a PrStory (run prtool validate for the findings).");
                return InvalidExitCode;
            }

            if (asJson)
            {
                var array = new JsonArray();
                foreach (Tour t in parsed.Tours)
                {
                    array.Add(new JsonObject
                    {
                        ["id"] = t.Id,
                        ["title"] = t.Title,
                        ["groupId"] = t.GroupId,
                        ["steps"] = t.Steps.Count,
                        ["maxDepth"] = MaxDepth(t),
                        ["contextFiles"] = new JsonArray([.. ContextFiles(parsed, t).Select(c => (JsonNode?)JsonValue.Create(c))]),
                    });
                }

                output.WriteLine(array.ToJsonString());
            }
            else
            {
                foreach (Tour t in parsed.Tours)
                {
                    output.WriteLine(string.Join('\t', FilesCommand.Echo(t.Id), FilesCommand.Echo(t.Title).Replace('\t', ' '), FilesCommand.Echo(t.GroupId ?? "-"), t.Steps.Count.ToString(CultureInfo.InvariantCulture), MaxDepth(t).ToString(CultureInfo.InvariantCulture), ContextColumn(parsed, t)));
                }
            }

            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Usage(error, $"{ex.GetType().Name} reading the story.", null);
        }
    }

    private static string ContextColumn(PrStory story, Tour tour)
    {
        List<string> files = ContextFiles(story, tour);
        return files.Count == 0 ? "-" : string.Join(',', files.Select(FilesCommand.Echo));
    }

    /// <summary>
    /// The distinct context files a trail depends on, from the story alone: anchors (origin and steps) whose path is not the
    /// anchor path of any change (every diff file has one, by full coverage). With a source: <c>owner/repo@sha path</c>;
    /// otherwise the PR repository's file, as the path.
    /// </summary>
    private static List<string> ContextFiles(PrStory story, Tour tour)
    {
        var diffPaths = story.Changes.Select(c => c.Anchor.Path).ToHashSet(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (Anchor? a in new[] { tour.Origin }.Concat(tour.Steps.Select(s => s.Anchor)))
        {
            if (a is null || (a.Source is null && diffPaths.Contains(a.Path)))
            {
                continue;
            }

            string entry = a.Source is null ? a.Path : $"{a.Source.Owner}/{a.Source.Repo}@{a.Source.Sha} {a.Path}";
            if (!result.Contains(entry, StringComparer.Ordinal))
            {
                result.Add(entry);
            }
        }

        return result;
    }

    private static int MaxDepth(Tour tour) => tour.Steps.Count == 0 ? 0 : tour.Steps.Max(s => s.Depth ?? 0);

    private static int Usage(TextWriter error, string message, string? usage)
    {
        error.WriteLine("error: " + message);
        if (usage is not null)
        {
            error.WriteLine("usage: " + usage);
        }

        return UsageExitCode;
    }

    private static string Absolute(CliHost host, string path) => FilesCommand.Absolute(host, path);
}
