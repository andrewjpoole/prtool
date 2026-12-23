using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Core.Diff;
using PrTooling.Core.Validation;
using static PrTooling.Core.Tests.Validation.ValidationTestData;

namespace PrTooling.Core.Tests.Validation;

/// <summary>
/// WI-04 acceptance (h3) and (h4), Gandalf rulings 88dc199e points 3 and 4: INV-KIND-1 keys on the
/// /dev/null paths of README §3, and a reference to a duplicated id is resolved but not followed.
/// </summary>
public sealed class ContractPointTests
{
    // Binary entries with no ---/+++ lines: status binary, and /dev/null from the file mode line.
    private const string BinaryAdd =
        "diff --git a/assets/new.bin b/assets/new.bin\n" +
        "new file mode 100644\n" +
        "index 0000000..8a9b0c1\n" +
        "Binary files /dev/null and b/assets/new.bin differ\n";

    private const string BinaryDelete =
        "diff --git a/assets/old.bin b/assets/old.bin\n" +
        "deleted file mode 100644\n" +
        "index 9b0c1d2..0000000\n" +
        "Binary files a/assets/old.bin and /dev/null differ\n";

    public static TheoryData<string, string, string, bool> KindRows => new()
    {
        // entry, kind, anchor side, valid
        { BinaryAdd, "add", "head", true },
        { BinaryAdd, "delete", "head", false },
        { BinaryDelete, "delete", "base", true },
        { BinaryDelete, "add", "base", false },
    };

    [Theory]
    [MemberData(nameof(KindRows))]
    public void Inv_kind_1_treats_a_binary_added_or_deleted_file_as_added_or_deleted(string entry, string kind, string side, bool valid)
    {
        (byte[] story, byte[] diff, DiffFileEntry file) = WithFileUnitChange(entry, kind, side);

        // The point of the row: the file's status is binary, not added or deleted.
        Assert.Equal(DiffFileStatus.Binary, file.Status);
        ValidationResult result = StoryValidator.Instance.Validate(story, diff);

        if (valid)
        {
            Assert.Empty(result.Violations);
        }
        else
        {
            Violation violation = Assert.Single(result.Violations);
            Assert.Equal((ViolationCodes.Kind1, "/changes/6/kind"), (violation.Code, violation.Pointer));
        }
    }

    [Fact]
    public void A_parent_id_cycle_through_a_duplicated_id_is_inv_id_1_only()
    {
        // g0 -> "g1" (duplicated) and g1 -> g0. Following either copy of g1 would close a cycle (INV-GRP-3).
        JsonObject root = Story();
        root["groups"]![0]!["parentId"] = "g1";
        root["groups"]![2]!["id"] = "g1";

        Violation violation = Assert.Single(Validate(root).Violations);
        Assert.Equal((ViolationCodes.Id1, "/groups/2/id"), (violation.Code, violation.Pointer));
    }

    [Fact]
    public void A_group_with_a_duplicated_parent_id_is_nobodys_sibling()
    {
        // Two groups whose parentId "gd" is duplicated share an order. Not followed: no INV-GRP-4.
        JsonObject root = Story();
        var groups = root["groups"]!.AsArray();
        groups.Add(Group("gd", null, 1, "c4"));
        groups.Add(Group("gd", null, 2, "c5"));
        groups.Add(Group("gx", "gd", 0, "c1"));
        groups.Add(Group("gy", "gd", 0, "c2"));

        Assert.Equal(
            [(ViolationCodes.Id1, "/groups/4/id")],
            Validate(root).Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Fact]
    public void A_group_with_a_duplicated_parent_id_has_no_ancestors()
    {
        // gx names "gd" (duplicated) as parent and repeats a direct change of each copy. Not followed: no INV-GRP-5.
        JsonObject root = Story();
        var groups = root["groups"]!.AsArray();
        groups.Add(Group("gd", null, 1, "c4"));
        groups.Add(Group("gd", null, 2, "c5"));
        groups.Add(Group("gx", "gd", 0, "c4", "c5"));

        Assert.Equal(
            [(ViolationCodes.Id1, "/groups/4/id")],
            Validate(root).Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Fact]
    public void A_group_whose_own_copy_is_the_duplicated_parent_is_not_followed_either()
    {
        // README §9.3: "This holds even when one of the duplicates is the referring node itself."
        JsonObject root = Story();
        var groups = root["groups"]!.AsArray();
        groups.Add(Group("gd", "gd", 1, "c4"));
        groups.Add(Group("gd", null, 2, "c5"));

        Assert.Equal(
            [(ViolationCodes.Id1, "/groups/4/id")],
            Validate(root).Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Fact]
    public void A_reply_cycle_through_a_duplicated_in_reply_to_id_is_inv_id_1_only()
    {
        // cm1 -> "cm2" (duplicated), cm2 -> cm1. Following either copy of cm2 would close a cycle (INV-LNK-3).
        JsonObject root = Story();
        var comments = root["comments"]!.AsArray();
        comments[0]!["inReplyToId"] = "cm2";
        comments.Add(comments[1]!.DeepClone());

        Violation violation = Assert.Single(Validate(root).Violations);
        Assert.Equal((ViolationCodes.Id1, "/comments/2/id"), (violation.Code, violation.Pointer));
    }

    [Fact]
    public void A_self_reply_through_a_duplicated_id_is_inv_id_1_only()
    {
        JsonObject root = Story();
        var comments = root["comments"]!.AsArray();
        JsonNode copy = comments[1]!.DeepClone();
        copy["inReplyToId"] = "cm2";
        comments.Add(copy);

        Assert.Equal(
            [(ViolationCodes.Id1, "/comments/2/id")],
            Validate(root).Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Fact]
    public void Without_the_duplicate_the_same_cycles_are_reported()
    {
        // Control rows: the cycle fixtures above do close a cycle once the id is unique.
        JsonObject groups = Story();
        groups["groups"]![0]!["parentId"] = "g1";
        Assert.Contains(Validate(groups).Violations, v => v.Code == ViolationCodes.Grp3);

        JsonObject comments = Story();
        comments["comments"]![0]!["inReplyToId"] = "cm2";
        Assert.Contains(Validate(comments).Violations, v => v.Code == ViolationCodes.Lnk3);
    }

    private static JsonObject Story() => JsonNode.Parse(ExampleStory)!.AsObject();

    private static ValidationResult Validate(JsonObject story) =>
        StoryValidator.Instance.Validate(Encoding.UTF8.GetBytes(story.ToJsonString()), ExampleDiff);

    private static JsonObject Group(string id, string? parentId, int order, params string[] changeIds)
    {
        var group = new JsonObject { ["id"] = id, ["title"] = "t " + id, ["order"] = order };
        if (parentId is not null)
        {
            group["parentId"] = parentId;
        }

        group["changeIds"] = new JsonArray([.. changeIds.Select(c => (JsonNode)JsonValue.Create(c))]);
        return group;
    }

    private static (byte[] Story, byte[] Diff, DiffFileEntry File) WithFileUnitChange(string entry, string kind, string side)
    {
        byte[] diff = [.. ExampleDiff, .. Encoding.UTF8.GetBytes(entry)];
        ParsedDiff parsed = DiffParser.Parse(diff).Diff!;
        DiffFileEntry file = parsed.Files[^1];
        string path = side == "head" ? file.NewPath : file.OldPath;

        JsonObject root = Story();
        root["diffFingerprint"] = parsed.Fingerprint;
        JsonNode change = root["changes"]![5]!.DeepClone(); // c6, the example's f1- change
        change["id"] = "c7";
        change["hunkRef"] = file.FileRef;
        change["kind"] = kind;
        change["anchor"] = new JsonObject { ["path"] = path, ["side"] = side };
        root["changes"]!.AsArray().Add(change);
        root["ungroupedChangeIds"]!.AsArray().Add("c7");
        return (Encoding.UTF8.GetBytes(root.ToJsonString()), diff, file);
    }
}
