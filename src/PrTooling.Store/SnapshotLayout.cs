using PrTooling.Core.Model;
using PrTooling.Store.Json;

namespace PrTooling.Store;

/// <summary>The on-disk layout of one snapshot (M0-plan WI-06), relative to its directory.</summary>
public static class SnapshotLayout
{
    public const string SnapshotFormatVersion = "1";
    public const string Manifest = "manifest.json";
    public const string AuthorVisible = "author-visible";
    public const string EvalOnly = "eval-only";
    public const string Diff = "author-visible/diff.patch";

    /// <summary>
    /// The context partition (files fetched on demand from GitHub, outside the diff). It is not listed in the
    /// manifest and no manifest reader can reach it; only <see cref="ContextFiles"/> touches it.
    /// </summary>
    internal const string Context = "context";

    /// <summary>Largest manifest the readers accept.</summary>
    internal const long MaxManifestBytes = 16L * 1024 * 1024;

    /// <summary>Largest stored file the readers accept.</summary>
    internal const long MaxFileBytes = 512L * 1024 * 1024;

    /// <summary><c>fixtures/raw/&lt;owner&gt;/&lt;repo&gt;/&lt;n&gt;</c> below the repository root, for a valid PR reference.</summary>
    public static string SnapshotDirectory(string rawRoot, PrRef prRef)
    {
        ArgumentNullException.ThrowIfNull(rawRoot);
        ValueRules.RequirePrRef(prRef);
        return Path.Join(rawRoot, prRef.Owner, prRef.Repo, prRef.Number.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The stored path of a touched file: <c>author-visible/files/&lt;base|head&gt;/&lt;path&gt;</c>.</summary>
    internal static string TouchedFile(Side side, string path) => $"{AuthorVisible}/files/{ValueRules.SideName(side)}/{path}";
}
