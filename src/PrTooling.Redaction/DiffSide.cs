namespace PrTooling.Redaction;

/// <summary>Which side of a PR a location refers to (docs/schema/README.md §2).</summary>
public enum DiffSide
{
    /// <summary>The old side: content at the base SHA.</summary>
    Base,

    /// <summary>The new side: content at the head SHA.</summary>
    Head,
}
