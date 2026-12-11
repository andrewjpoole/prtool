using System.Text.Json;
using PrTooling.Core.Model;
using PrTooling.Redaction;
using PrTooling.Store.Json;

namespace PrTooling.Store;

/// <summary>
/// Writes <c>security-findings.json</c> in exactly the redaction-spec §6 format, schema
/// <c>docs/schema/security-findings.v1.schema.json</c> (design review c31282c6). WI-07s calls it; it
/// never writes this JSON itself.
/// <list type="bullet">
/// <item>Positive projection: each finding is written field by field from the §6 list (id,
/// category, severity, detectorId, path, side, line, diffChange, placeholderId). There is no value
/// field and no column field, ever (user directive 2026-12-11: whole lines only).</item>
/// <item><c>counts</c> is derived here from the findings, per category.</item>
/// <item><c>side</c>, <c>severity</c> and <c>diffChange</c> are mapped by explicit switches; a
/// value outside the enum is refused.</item>
/// <item>Every value is checked against its schema rule first; nothing is written for invalid input.</item>
/// </list>
/// </summary>
public static class SecurityFindingsWriter
{
    public const string SchemaVersion = "1";

    public static byte[] Write(
        PrRef prRef,
        string redactionPolicyVersion,
        DateTimeOffset scannedAt,
        IReadOnlyList<SecretFinding> findings,
        IReadOnlyList<ExcludedFile> excludedFiles)
    {
        ValueRules.RequirePrRef(prRef);
        ArgumentNullException.ThrowIfNull(redactionPolicyVersion);
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(excludedFiles);
        ValueRules.Require(ValueRules.PolicyVersion().IsMatch(redactionPolicyVersion), "redactionPolicyVersion");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (SecretFinding finding in findings)
        {
            ArgumentNullException.ThrowIfNull(finding);
            ValueRules.Require(finding.Id is not null && ValueRules.FindingId().IsMatch(finding.Id) && ids.Add(finding.Id), "findings[].id (pattern, unique)");
            ValueRules.Require(finding.Category is not null && ValueRules.Category().IsMatch(finding.Category), "findings[].category");
            ValueRules.Require(finding.DetectorId is not null && ValueRules.DetectorId().IsMatch(finding.DetectorId), "findings[].detectorId");
            ValueRules.Require(ValueRules.IsPath(finding.Path), "findings[].path");
            ValueRules.Require(finding.Line >= 1, "findings[].line");
            ValueRules.Require(finding.PlaceholderId is not null && ValueRules.PlaceholderId().IsMatch(finding.PlaceholderId), "findings[].placeholderId");
            counts[finding.Category!] = counts.GetValueOrDefault(finding.Category!) + 1;
        }

        foreach (ExcludedFile excluded in excludedFiles)
        {
            RequireExcludedFile(excluded);
        }

        return StoreJson.Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("schemaVersion", SchemaVersion);
            w.WriteString("redactionPolicyVersion", redactionPolicyVersion);
            w.WriteStartObject("pr");
            w.WriteString("owner", prRef.Owner);
            w.WriteString("repo", prRef.Repo);
            w.WriteNumber("number", prRef.Number);
            w.WriteString("headSha", prRef.HeadSha);
            w.WriteEndObject();
            w.WriteString("scannedAt", StoreJson.FormatTimestamp(scannedAt));
            w.WriteStartArray("findings");
            foreach (SecretFinding f in findings)
            {
                w.WriteStartObject();
                w.WriteString("id", f.Id);
                w.WriteString("category", f.Category);
                w.WriteString("severity", ValueRules.SeverityName(f.Severity));
                w.WriteString("detectorId", f.DetectorId);
                w.WriteString("path", f.Path);
                w.WriteString("side", ValueRules.SideName(f.Side));
                w.WriteNumber("line", f.Line);
                w.WriteString("diffChange", ValueRules.DiffChangeName(f.DiffChange));
                w.WriteString("placeholderId", f.PlaceholderId);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            WriteExcludedFiles(w, excludedFiles);
            w.WriteStartObject("counts");
            foreach (KeyValuePair<string, int> count in counts)
            {
                w.WriteNumber(count.Key, count.Value);
            }

            w.WriteEndObject();
            w.WriteEndObject();
        });
    }

    internal static void RequireExcludedFile(ExcludedFile excluded)
    {
        ArgumentNullException.ThrowIfNull(excluded);
        ValueRules.Require(ValueRules.IsPath(excluded.Path), "excludedFiles[].path");
        ValueRules.Require(excluded.Reason is not null && ValueRules.Reason().IsMatch(excluded.Reason), "excludedFiles[].reason");
        _ = ValueRules.SideName(excluded.Side);
    }

    internal static void WriteExcludedFiles(Utf8JsonWriter w, IReadOnlyList<ExcludedFile> excludedFiles)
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
