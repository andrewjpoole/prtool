using System.Security.Cryptography;
using PrTooling.Core.Model;
using PrTooling.Store.Io;
using PrTooling.Store.Json;
using PrTooling.Store.Projection;

namespace PrTooling.Store;

/// <summary>
/// The author-visible reader of one snapshot (M0-plan WI-06 "Types"; design review c31282c6).
/// Every read is of a file the manifest lists in the <c>author-visible</c> partition, through
/// <see cref="SafeDirectory"/> (no links, canonical path), and is checked against its SHA-256.
/// No member returns eval-only data, a filesystem path or the snapshot root.
/// </summary>
public sealed class AuthorVisibleSnapshot : IAuthorVisibleSnapshotReader
{
    private readonly SafeDirectory _directory;
    private readonly SnapshotManifest _manifest;

    private AuthorVisibleSnapshot(SafeDirectory directory, SnapshotManifest manifest)
    {
        _directory = directory;
        _manifest = manifest;
    }

    public PrRef PrRef => _manifest.PrRef;

    /// <summary>Opens the snapshot in <paramref name="snapshotDirectory"/> (fixtures/raw/&lt;owner&gt;/&lt;repo&gt;/&lt;n&gt;).</summary>
    /// <exception cref="SnapshotException">The directory, its manifest or a path in it is refused.</exception>
    public static IAuthorVisibleSnapshotReader Open(string snapshotDirectory)
    {
        SafeDirectory directory = SafeDirectory.Open(snapshotDirectory);
        return new AuthorVisibleSnapshot(directory, SnapshotManifest.Read(directory));
    }

    public ReadOnlyMemory<byte> ReadDiff()
    {
        byte[] diff = _manifest.ReadVerified(_directory, SnapshotLayout.Diff, SnapshotLayout.AuthorVisible);
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(diff)), _manifest.DiffSha256, StringComparison.Ordinal))
        {
            throw new SnapshotException("refused: author-visible/diff.patch does not match the manifest's diffSha256.");
        }

        return diff;
    }

    public ReadOnlyMemory<byte> ReadPullRequest() =>
        _manifest.ReadVerified(_directory, SnapshotFieldAllowlist.PrJson, SnapshotLayout.AuthorVisible);

    public ReadOnlyMemory<byte> ReadCommits() =>
        _manifest.ReadVerified(_directory, SnapshotFieldAllowlist.CommitsJson, SnapshotLayout.AuthorVisible);

    public byte[]? TryReadFile(Side side, string path)
    {
        if (!ValueRules.IsPath(path))
        {
            throw new ArgumentException("The path must satisfy the schema path rule (repository-relative, no trailing slash).", nameof(path));
        }

        string relative = SnapshotLayout.TouchedFile(side, path);

        // Only listed author-visible files exist for this reader. An unlisted path (never fetched,
        // excluded, or an alias the filesystem would fold onto a listed one) is unknown.
        return _manifest.Files.TryGetValue(relative, out SnapshotManifest.Entry? entry) && entry.Partition == SnapshotLayout.AuthorVisible
            ? _manifest.ReadVerified(_directory, relative, SnapshotLayout.AuthorVisible)
            : null;
    }
}
