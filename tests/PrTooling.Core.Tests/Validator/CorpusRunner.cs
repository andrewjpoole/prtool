using System.Text.Json;
using PrTooling.Core.Model;
using PrTooling.Core.Validation;

namespace PrTooling.Core.Tests.Validator;

/// <summary>
/// Runs one WI-10 case through the WI-04 validator with the inputs of README §9.5: the raw document
/// bytes (never File.ReadAllText, which would hide BOM and UTF-8 faults), diff.patch, the snapshot.json
/// prRef and the files/&lt;side&gt;/&lt;path&gt; lookup.
/// </summary>
internal static class CorpusRunner
{
    public static ValidationResult Run(ValidatorCase c)
    {
        byte[] document = File.ReadAllBytes(c.DocumentPath);
        byte[]? diff = File.Exists(c.DiffPath) ? File.ReadAllBytes(c.DiffPath) : null;
        FileContentLookup? files = Directory.Exists(c.FilesDirectory) ? (side, path) => Lookup(c, side, path) : null;

        Func<string, string, string, string, byte[]?>? contextFiles = Directory.Exists(c.ContextDirectory) ? (owner, repo, sha, path) => ContextLookup(c, owner, repo, sha, path) : null;

        return c.Kind == CaseDocumentKind.Story
            ? StoryValidator.Instance.Validate(document, diff ?? throw new InvalidDataException($"{c.Name}: a story case needs a diff."), SnapshotPrRef(c), files, contextFiles)
            : ReviewStateValidator.Instance.Validate(document, diff is null ? (ReadOnlyMemory<byte>?)null : diff, files);
    }

    private static byte[]? Lookup(ValidatorCase c, Side side, string path)
    {
        Assert.True(RepoPath.IsValid(path), "The validator asked the lookup for a path that is not a valid repository path.");
        string file = Path.Combine([c.FilesDirectory, side == Side.Base ? "base" : "head", .. path.Split('/')]);
        return File.Exists(file) ? File.ReadAllBytes(file) : null;
    }

    private static byte[]? ContextLookup(ValidatorCase c, string owner, string repo, string sha, string path)
    {
        Assert.True(RepoPath.IsValid(path), "The validator asked the context lookup for a path that is not a valid repository path.");
        string file = Path.Combine([c.ContextDirectory, owner, repo, sha, .. path.Split('/')]);
        return File.Exists(file) ? File.ReadAllBytes(file) : null;
    }

    private static PrRef? SnapshotPrRef(ValidatorCase c)
    {
        if (!File.Exists(c.SnapshotPath))
        {
            return null;
        }

        using JsonDocument snapshot = JsonDocument.Parse(File.ReadAllBytes(c.SnapshotPath));
        JsonElement prRef = snapshot.RootElement.GetProperty("prRef");
        return new PrRef
        {
            Owner = prRef.GetProperty("owner").GetString()!,
            Repo = prRef.GetProperty("repo").GetString()!,
            Number = prRef.GetProperty("number").GetInt32(),
            BaseSha = prRef.GetProperty("baseSha").GetString()!,
            HeadSha = prRef.GetProperty("headSha").GetString()!,
        };
    }
}
