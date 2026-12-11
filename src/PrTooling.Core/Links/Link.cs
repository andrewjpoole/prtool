using System.Diagnostics.CodeAnalysis;
using PrTooling.Core.Model;

namespace PrTooling.Core.Links;

/// <summary>
/// A parsed link (README §7.1, §7.2): <see cref="PrLink"/> (<c>pr://</c>), <see cref="CommentLink"/>
/// (<c>comment://</c>) or <see cref="GroupLink"/> (<c>group://</c>). Parsing checks the grammar
/// only. Resolution against a document (INV-LNK-1) is the validator's job.
/// </summary>
public abstract record Link
{
    private protected Link()
    {
    }

    /// <summary>The canonical text of the link.</summary>
    public abstract string Format();

    public static bool TryParse(string? text, [NotNullWhen(true)] out Link? link, [NotNullWhen(false)] out string? error)
    {
        link = null;
        if (text is null)
        {
            error = "A link must not be null.";
            return false;
        }

        if (text.StartsWith(PrLink.Scheme, StringComparison.Ordinal))
        {
            bool ok = PrLink.TryParse(text, out PrLink? pr, out error);
            link = pr;
            return ok;
        }

        if (text.StartsWith(CommentLink.Scheme, StringComparison.Ordinal))
        {
            return TryParseId(text, CommentLink.Scheme, id => new CommentLink(id), out link, out error);
        }

        if (text.StartsWith(GroupLink.Scheme, StringComparison.Ordinal))
        {
            return TryParseId(text, GroupLink.Scheme, id => new GroupLink(id), out link, out error);
        }

        error = "A link must start with pr://, comment:// or group://.";
        return false;
    }

    /// <exception cref="FormatException">The text is not a valid link.</exception>
    public static Link Parse(string text) =>
        TryParse(text, out Link? link, out string? error) ? link : throw new FormatException(error);

    private static bool TryParseId(string text, string scheme, Func<string, Link> create, out Link? link, out string? error)
    {
        string id = text[scheme.Length..];
        if (!DocumentId.IsValid(id))
        {
            link = null;
            error = $"The id after {scheme} must match the schema id pattern ([A-Za-z][A-Za-z0-9_-]{{0,63}}).";
            return false;
        }

        link = create(id);
        error = null;
        return true;
    }
}

/// <summary><c>comment://&lt;id&gt;</c>: resolves to the comment with that id.</summary>
public sealed record CommentLink : Link
{
    public const string Scheme = "comment://";

    public CommentLink(string commentId)
    {
        if (!DocumentId.IsValid(commentId))
        {
            throw new ArgumentException("Not a valid schema id.", nameof(commentId));
        }

        CommentId = commentId;
    }

    public string CommentId { get; }

    public override string Format() => Scheme + CommentId;

    public override string ToString() => Format();
}

/// <summary><c>group://&lt;id&gt;</c>: resolves to the group with that id.</summary>
public sealed record GroupLink : Link
{
    public const string Scheme = "group://";

    public GroupLink(string groupId)
    {
        if (!DocumentId.IsValid(groupId))
        {
            throw new ArgumentException("Not a valid schema id.", nameof(groupId));
        }

        GroupId = groupId;
    }

    public string GroupId { get; }

    public override string Format() => Scheme + GroupId;

    public override string ToString() => Format();
}
