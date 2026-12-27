using System.Globalization;
using PrTooling.Core.Diff;
using PrTooling.Core.Json;
using PrTooling.Core.Model;

namespace PrTooling.Core.Validation;

/// <summary>The PrStory validator (README §9). Stateless and thread-safe.</summary>
public sealed class StoryValidator : IStoryValidator
{
    public static StoryValidator Instance { get; } = new();

    public ValidationResult Validate(ReadOnlyMemory<byte> story, ReadOnlyMemory<byte> diff, PrRef? snapshotPrRef = null, FileContentLookup? files = null, Func<string, string, string, string, byte[]?>? contextFiles = null)
    {
        var violations = new List<Violation>();

        // Stages 1 and 2.
        PrStory? document = DocumentStages.Load(story, DocumentStages.PrStorySchemaId, PrToolJsonContext.Default.PrStory, violations);
        if (document is null)
        {
            return new ValidationResult(violations, snapshotBindingChecked: false);
        }

        // Stage 3: all three INV-DIFF rules, except INV-DIFF-1 when INV-DIFF-2 fails.
        DiffParseResult parsed = DiffParser.Parse(diff.Span);
        if (!parsed.Succeeded)
        {
            foreach (DiffError error in parsed.Errors)
            {
                violations.Add(new Violation(
                    ViolationCodes.Diff2,
                    string.Empty,
                    string.Create(CultureInfo.InvariantCulture, $"The diff does not parse at diff line {error.DiffLineNumber}: {error.Message}")));
            }
        }
        else if (!string.Equals(parsed.Diff!.Fingerprint, document.DiffFingerprint, StringComparison.Ordinal))
        {
            violations.Add(new Violation(ViolationCodes.Diff1, "/diffFingerprint", $"does not equal the fingerprint of the diff ({parsed.Diff.Fingerprint})."));
        }

        if (snapshotPrRef is not null && !SamePrRef(document.PrRef, snapshotPrRef))
        {
            violations.Add(new Violation(
                ViolationCodes.Diff3,
                "/prRef",
                $"does not equal the snapshot manifest's prRef (differs in: {string.Join(", ", PrRefDifferences(document.PrRef, snapshotPrRef))})."));
        }

        if (violations.Count == 0)
        {
            // Stage 4.
            new StoryInvariants(document, parsed.Diff!, files, violations, contextFiles).Run();
        }

        return new ValidationResult(violations, snapshotBindingChecked: snapshotPrRef is not null);
    }

    /// <summary>INV-DIFF-3: all five fields equal, exactly (ordinal for strings).</summary>
    internal static bool SamePrRef(PrRef a, PrRef b) => PrRefDifferences(a, b).Count == 0;

    // A list, not an iterator: the compiler-generated iterator references System.Environment, which
    // Core must not (ADR-0001 §4 purity scan).
    private static List<string> PrRefDifferences(PrRef a, PrRef b)
    {
        var differences = new List<string>();
        if (!string.Equals(a.Owner, b.Owner, StringComparison.Ordinal))
        {
            differences.Add("owner");
        }

        if (!string.Equals(a.Repo, b.Repo, StringComparison.Ordinal))
        {
            differences.Add("repo");
        }

        if (a.Number != b.Number)
        {
            differences.Add("number");
        }

        if (!string.Equals(a.BaseSha, b.BaseSha, StringComparison.Ordinal))
        {
            differences.Add("baseSha");
        }

        if (!string.Equals(a.HeadSha, b.HeadSha, StringComparison.Ordinal))
        {
            differences.Add("headSha");
        }

        return differences;
    }
}
