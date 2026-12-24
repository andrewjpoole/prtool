using System.Text.Json;
using PrTooling.Redaction;
using PrTooling.Store.Json;

namespace PrTooling.Store;

/// <summary>The manifest's <c>excludedFiles[]</c> (redaction-spec §3.8): checked, then written field by field.</summary>
internal static class ExcludedFilesJson
{
    public static void Require(ExcludedFile excluded)
    {
        ArgumentNullException.ThrowIfNull(excluded);
        ValueRules.Require(ValueRules.IsPath(excluded.Path), "excludedFiles[].path");
        ValueRules.Require(excluded.Reason is not null && ValueRules.Reason().IsMatch(excluded.Reason), "excludedFiles[].reason");
        _ = ValueRules.SideName(excluded.Side);
    }

    public static void Write(Utf8JsonWriter w, IReadOnlyList<ExcludedFile> excludedFiles)
    {
        w.WriteStartArray("excludedFiles");
        foreach (ExcludedFile e in excludedFiles)
        {
            w.WriteStartObject();
            w.WriteString("path", e.Path);
            w.WriteString("side", ValueRules.SideName(e.Side));
            w.WriteString("reason", e.Reason);
            w.WriteEndObject();
        }

        w.WriteEndArray();
    }
}
