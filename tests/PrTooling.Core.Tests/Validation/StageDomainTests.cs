using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Core.Model;
using PrTooling.Core.Validation;
using static PrTooling.Core.Tests.Validation.ValidationTestData;

namespace PrTooling.Core.Tests.Validation;

/// <summary>
/// Elrond RC1 (REJECT 438d5dbd): README §9.2 stage stops and stage domains. INV-DIFF-3 alone still stops
/// the story before stage 4, and the ReviewState rules INV-RS-1 and INV-RS-2 do not need a diff.
/// </summary>
public sealed class StageDomainTests
{
    private static readonly PrRef OtherHead = ExamplePrRef with { HeadSha = new string('3', 40) };

    [Fact]
    public void Only_inv_diff_3_failing_still_stops_before_stage_4()
    {
        // A stage-4 fault (INV-GRP-4: g2 takes g1's order) that stage 4 reports on its own...
        JsonObject root = JsonNode.Parse(ExampleStory)!.AsObject();
        root["groups"]![2]!["order"] = 0;
        byte[] story = Encoding.UTF8.GetBytes(root.ToJsonString());
        Assert.Equal([ViolationCodes.Grp4], StoryValidator.Instance.Validate(story, ExampleDiff, ExamplePrRef).Violations.Select(v => v.Code));

        // ...is not reported once INV-DIFF-3 fails, although the diff parsed and its fingerprint matched.
        ValidationResult result = StoryValidator.Instance.Validate(story, ExampleDiff, OtherHead);

        Violation violation = Assert.Single(result.Violations);
        Assert.Equal((ViolationCodes.Diff3, "/prRef"), (violation.Code, violation.Pointer));
        Assert.True(result.SnapshotBindingChecked);
    }

    [Fact]
    public void Review_state_without_a_diff_still_reports_inv_rs_1()
    {
        JsonObject root = JsonNode.Parse(ExampleReviewState)!.AsObject();
        root["reviewedRanges"]![0]!["intervals"]![0]!["startLine"] = 18; // 18 > endLine 17

        ValidationResult result = ReviewStateValidator.Instance.Validate(Encoding.UTF8.GetBytes(root.ToJsonString()), diff: null);

        Violation violation = Assert.Single(result.Violations);
        Assert.Equal((ViolationCodes.Rs1, "/reviewedRanges/0/intervals/0"), (violation.Code, violation.Pointer));
    }

    [Fact]
    public void Review_state_without_a_diff_still_reports_inv_rs_2()
    {
        JsonObject root = JsonNode.Parse(ExampleReviewState)!.AsObject();
        root["reviewedRanges"]![1]!["path"] = root["reviewedRanges"]![0]!["path"]!.GetValue<string>();

        ValidationResult result = ReviewStateValidator.Instance.Validate(Encoding.UTF8.GetBytes(root.ToJsonString()), diff: null);

        Violation violation = Assert.Single(result.Violations);
        Assert.Equal((ViolationCodes.Rs2, "/reviewedRanges/1"), (violation.Code, violation.Pointer));
    }
}
