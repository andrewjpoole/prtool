using System.Text;
using PrTooling.Core.Diff;
using PrTooling.Store;

namespace PrTooling.Cli.Authoring;

/// <summary>
/// What the authoring commands (<c>hunks</c>, <c>coverage</c>) read: the author-visible diff of one
/// snapshot, through <see cref="AuthorVisibleSnapshot"/> only. Nothing here can reach eval-only data.
/// A failure is an <see cref="AuthoringInputException"/> that carries the error class and the path only.
/// </summary>
internal sealed record AuthoringInput(IAuthorVisibleSnapshotReader Reader, byte[] DiffBytes, ParsedDiff Diff)
{
    public static AuthoringInput Open(CliHost host, string snapshotArgument)
    {
        IAuthorVisibleSnapshotReader reader = OpenReader(host, snapshotArgument);
        try
        {
            byte[] bytes = reader.ReadDiff().ToArray();
            DiffParseResult parsed = DiffParser.Parse(bytes);
            if (parsed.Diff is null)
            {
                DiffError first = parsed.Errors[0];
                throw new AuthoringInputException($"error: {first.Code} (diff line {first.DiffLineNumber}) at {snapshotArgument}");
            }

            return new AuthoringInput(reader, bytes, parsed.Diff);
        }
        catch (Exception ex) when (ex is SnapshotException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The class and the path only: never the exception message.
            throw new AuthoringInputException($"error: {ex.GetType().Name} at {snapshotArgument}{Hint}");
        }
    }

    /// <summary>Opens the snapshot's author-visible reader without reading the diff.</summary>
    public static IAuthorVisibleSnapshotReader OpenReader(CliHost host, string snapshotArgument)
    {
        string path = Path.IsPathFullyQualified(snapshotArgument)
            ? snapshotArgument
            : Path.GetFullPath(snapshotArgument, host.CurrentDirectory());
        try
        {
            return AuthorVisibleSnapshot.Open(path);
        }
        catch (Exception ex) when (ex is SnapshotException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new AuthoringInputException($"error: {ex.GetType().Name} at {snapshotArgument}{Hint}");
        }
    }

    /// <summary>Appended to a refused-snapshot line: the usual mistake is naming the author-visible folder.</summary>
    internal const string Hint = " (--snapshot takes the snapshot directory fixtures/raw/<owner>/<repo>/<n>, not a folder inside it)";

    /// <summary>The raw diff split on LF; index 0 is diff line 1.</summary>
    public string[] DiffLines() => Encoding.UTF8.GetString(DiffBytes).Split('\n');
}

/// <summary>A refused or unreadable snapshot. The message is the whole stderr line.</summary>
internal sealed class AuthoringInputException : Exception
{
    public AuthoringInputException()
    {
    }

    public AuthoringInputException(string message)
        : base(message)
    {
    }

    public AuthoringInputException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
