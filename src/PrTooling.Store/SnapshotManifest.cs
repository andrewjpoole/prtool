using System.Security.Cryptography;
using System.Text.Json;
using PrTooling.Core.Model;
using PrTooling.Store.Io;
using PrTooling.Store.Json;

namespace PrTooling.Store;

/// <summary>
/// The fields of <c>manifest.json</c> the readers use, each read strictly (members the readers do not
/// use are not checked here; the schema covers them): duplicate members, an unknown
/// <c>snapshotFormatVersion</c>, a value of the wrong type or pattern, or a <c>files[]</c> entry whose
/// path does not lie in its stated partition are all refused (RA-3).
/// </summary>
internal sealed record SnapshotManifest(PrRef PrRef, string DiffSha256, IReadOnlyDictionary<string, SnapshotManifest.Entry> Files)
{
    internal sealed record Entry(string Partition, string Sha256);

    public static SnapshotManifest Read(SafeDirectory directory)
    {
        byte[] bytes = directory.ReadFile(SnapshotLayout.Manifest, SnapshotLayout.MaxManifestBytes);
        using JsonDocument document = StoreJson.Parse(bytes, SnapshotLayout.Manifest);
        JsonElement root = document.RootElement;
        Require(root.ValueKind == JsonValueKind.Object, "$");
        Require(String(root, "snapshotFormatVersion") == SnapshotLayout.SnapshotFormatVersion, "$.snapshotFormatVersion");

        Require(root.TryGetProperty("prRef", out JsonElement prRefElement) && prRefElement.ValueKind == JsonValueKind.Object, "$.prRef");
        int number = 0;
        Require(
            prRefElement.TryGetProperty("number", out JsonElement numberElement)
                && numberElement.ValueKind == JsonValueKind.Number
                && numberElement.TryGetInt32(out number),
            "$.prRef.number");
        var prRef = new PrRef
        {
            Owner = String(prRefElement, "owner") ?? string.Empty,
            Repo = String(prRefElement, "repo") ?? string.Empty,
            Number = number,
            BaseSha = String(prRefElement, "baseSha") ?? string.Empty,
            HeadSha = String(prRefElement, "headSha") ?? string.Empty,
        };
        try
        {
            ValueRules.RequirePrRef(prRef);
        }
        catch (SnapshotException ex)
        {
            throw new SnapshotException("refused: manifest.json $.prRef does not match its schema rule.", ex);
        }

        string? diffSha256 = String(root, "diffSha256");
        Require(diffSha256 is not null && ValueRules.Sha256().IsMatch(diffSha256), "$.diffSha256");

        Require(root.TryGetProperty("files", out JsonElement filesElement) && filesElement.ValueKind == JsonValueKind.Array, "$.files");
        var files = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (JsonElement file in filesElement.EnumerateArray())
        {
            Require(file.ValueKind == JsonValueKind.Object, "$.files[]");
            string? path = String(file, "path");
            string? partition = String(file, "partition");
            string? sha256 = String(file, "sha256");
            Require(path is not null && ValueRules.IsStoredPath(path), "$.files[].path");
            Require(partition is SnapshotLayout.AuthorVisible or SnapshotLayout.EvalOnly, "$.files[].partition");
            Require(path!.StartsWith(partition + "/", StringComparison.Ordinal), "$.files[].path (outside its partition)");
            Require(sha256 is not null && ValueRules.Sha256().IsMatch(sha256), "$.files[].sha256");
            Require(files.TryAdd(path, new Entry(partition!, sha256!)), "$.files[].path (listed twice)");
        }

        return new SnapshotManifest(prRef, diffSha256!, files);
    }

    /// <summary>Reads a listed file of the given partition and checks its SHA-256 against the manifest.</summary>
    public byte[] ReadVerified(SafeDirectory directory, string relative, string partition)
    {
        if (!Files.TryGetValue(relative, out Entry? entry) || entry.Partition != partition)
        {
            throw new SnapshotException($"refused: '{relative}' is not listed in the manifest's {partition} partition.");
        }

        byte[] bytes = directory.ReadFile(relative, SnapshotLayout.MaxFileBytes);
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), entry.Sha256, StringComparison.Ordinal))
        {
            throw new SnapshotException($"refused: '{relative}' does not match its SHA-256 in the manifest.");
        }

        return bytes;
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static void Require(bool condition, string at)
    {
        if (!condition)
        {
            throw new SnapshotException($"refused: manifest.json {at} is missing or does not match its schema rule.");
        }
    }
}
