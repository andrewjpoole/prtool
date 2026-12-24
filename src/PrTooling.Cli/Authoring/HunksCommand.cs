using System.CommandLine;
using System.Text;
using System.Text.Json;

namespace PrTooling.Cli.Authoring;

/// <summary>
/// <c>prtool hunks --snapshot &lt;dir&gt; [--json] [--hunk &lt;id&gt;]</c>: the diff as units with stable
/// ids, read only from the author-visible snapshot. The retro-author's input: ids to cite in a
/// PrStory, and one hunk's text on request. Standard output only. Errors name the error class and
/// the path, never content.
/// Exit codes: 0 listed, 1 no such id (with --hunk), 2 usage or I/O error.
/// </summary>
internal static class HunksCommand
{
    public const string Name = "hunks";
    public const int NotFoundExitCode = 1;
    public const int UsageExitCode = 2;

    public static Command Create(CliHost host)
    {
        var snapshot = new Option<string?>("--snapshot") { Description = "Snapshot directory (fixtures/raw/<owner>/<repo>/<n>). Only the author-visible partition is read." };
        var json = new Option<bool>("--json") { Description = "Machine-readable output." };
        var hunk = new Option<string?>("--hunk") { Description = "Print the text of one unit (an h1- hunk id or an f1- file id) instead of the list." };
        var command = new Command(Name, "List the diff as hunks with stable ids (the units a PrStory covers). Exit 0 ok, 1 unknown --hunk id, 2 usage or I/O error.");
        command.Options.Add(snapshot);
        command.Options.Add(json);
        command.Options.Add(hunk);
        command.SetAction(parseResult => Run(
            host,
            parseResult.GetValue(snapshot),
            parseResult.GetValue(json),
            parseResult.GetValue(hunk),
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error));
        return command;
    }

    internal static int Run(CliHost host, string? snapshot, bool asJson, string? hunkId, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrEmpty(snapshot))
        {
            error.WriteLine("error: --snapshot <dir> is required.");
            error.WriteLine("usage: prtool hunks --snapshot <dir> [--json] [--hunk <id>]");
            return UsageExitCode;
        }

        try
        {
            AuthoringInput input = AuthoringInput.Open(host, snapshot);
            string[] lines = input.DiffLines();
            IReadOnlyList<HunkInfo> units = HunkCatalog.Build(input.Diff, lines);

            if (hunkId is not null)
            {
                HunkInfo? found = units.FirstOrDefault(u => string.Equals(u.Id, hunkId, StringComparison.Ordinal));
                if (found is null)
                {
                    error.WriteLine("error: no hunk or file unit with that id in this snapshot (list them with: prtool hunks --snapshot <dir>).");
                    return NotFoundExitCode;
                }

                string text = HunkCatalog.Text(found, lines);
                if (asJson)
                {
                    output.WriteLine(Json(w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("id", found.Id);
                        w.WriteString("path", found.Path);
                        w.WriteString("kind", found.Kind);
                        w.WriteString("text", text);
                        w.WriteEndObject();
                    }));
                }
                else
                {
                    output.WriteLine(text);
                }

                return 0;
            }

            if (asJson)
            {
                output.WriteLine(Json(w => WriteList(w, input, units)));
            }
            else
            {
                foreach (HunkInfo u in units)
                {
                    output.WriteLine(Row(u));
                }
            }

            return 0;
        }
        catch (AuthoringInputException ex)
        {
            error.WriteLine(ex.Message);
            return UsageExitCode;
        }
    }

    private static string Row(HunkInfo u)
    {
        string path = u.Kind == "rename" && u.OldPath != u.NewPath ? $"{u.OldPath} -> {u.NewPath}" : u.Path;
        return string.Join(
            '\t',
            u.Id,
            u.Kind,
            path,
            HunkCatalog.Range(u.Old, '-'),
            HunkCatalog.Range(u.New, '+'),
            "+" + u.Added.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-" + u.Removed.ToString(System.Globalization.CultureInfo.InvariantCulture),
            u.Context);
    }

    private static void WriteList(Utf8JsonWriter w, AuthoringInput input, IReadOnlyList<HunkInfo> units)
    {
        w.WriteStartObject();
        w.WriteStartObject("prRef");
        w.WriteString("owner", input.Reader.PrRef.Owner);
        w.WriteString("repo", input.Reader.PrRef.Repo);
        w.WriteNumber("number", input.Reader.PrRef.Number);
        w.WriteString("baseSha", input.Reader.PrRef.BaseSha);
        w.WriteString("headSha", input.Reader.PrRef.HeadSha);
        w.WriteEndObject();
        w.WriteString("diffFingerprint", input.Diff.Fingerprint);
        w.WriteStartArray("hunks");
        foreach (HunkInfo u in units)
        {
            w.WriteStartObject();
            w.WriteString("id", u.Id);
            w.WriteString("unit", u.Unit);
            w.WriteString("fileId", u.FileId);
            w.WriteString("path", u.Path);
            WriteNullable(w, "oldPath", u.OldPath);
            WriteNullable(w, "newPath", u.NewPath);
            w.WriteString("kind", u.Kind);
            WriteRange(w, "oldRange", u.Old);
            WriteRange(w, "newRange", u.New);
            w.WriteNumber("added", u.Added);
            w.WriteNumber("removed", u.Removed);
            w.WriteString("context", u.Context);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteNullable(Utf8JsonWriter w, string name, string? value)
    {
        if (value is null)
        {
            w.WriteNull(name);
        }
        else
        {
            w.WriteString(name, value);
        }
    }

    private static void WriteRange(Utf8JsonWriter w, string name, HunkRange? range)
    {
        if (range is null)
        {
            w.WriteNull(name);
            return;
        }

        w.WriteStartObject(name);
        w.WriteNumber("start", range.Start);
        w.WriteNumber("count", range.Count);
        w.WriteEndObject();
    }

    internal static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
