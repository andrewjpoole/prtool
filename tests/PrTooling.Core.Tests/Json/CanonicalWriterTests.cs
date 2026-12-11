using System.Text;
using CsCheck;
using PrTooling.Core.Json;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Json;

/// <summary>
/// WI-03 deliverable: the canonical writer (2-space indent, LF, UTF-8 without BOM, schema property
/// order, nulls omitted), plus serialisation stability as a CsCheck property.
/// </summary>
public sealed class CanonicalWriterTests
{
    private static readonly PrStory Minimal = new()
    {
        SchemaVersion = "1.0",
        PrRef = new PrRef
        {
            Owner = "example-org",
            Repo = "example-repo",
            Number = 7,
            BaseSha = new string('1', 40),
            HeadSha = new string('2', 40),
        },
        DiffFingerprint = "dfp1-" + new string('0', 64),
        Producer = new Producer { Kind = ProducerKind.Tool, ToolVersion = "0.1.0" },
        Changes =
        [
            new Change
            {
                Id = "c1",
                HunkRef = "h1-0123456789abcdef",
                Kind = ChangeKind.Add,
                Tags = [],
                Anchor = new Anchor { Path = "src/A.cs", Side = Side.Head, StartLine = 1, EndLine = 2 },
            },
        ],
        Groups = [],
        UngroupedChangeIds = ["c1"],
        Comments = [],
        Tours = [],
    };

    [Fact]
    public void Writes_exact_canonical_text()
    {
        string expected = """
            {
              "schemaVersion": "1.0",
              "prRef": {
                "owner": "example-org",
                "repo": "example-repo",
                "number": 7,
                "baseSha": "1111111111111111111111111111111111111111",
                "headSha": "2222222222222222222222222222222222222222"
              },
              "diffFingerprint": "dfp1-0000000000000000000000000000000000000000000000000000000000000000",
              "producer": {
                "kind": "tool",
                "toolVersion": "0.1.0"
              },
              "changes": [
                {
                  "id": "c1",
                  "hunkRef": "h1-0123456789abcdef",
                  "kind": "add",
                  "tags": [],
                  "anchor": {
                    "path": "src/A.cs",
                    "side": "head",
                    "startLine": 1,
                    "endLine": 2
                  }
                }
              ],
              "groups": [],
              "ungroupedChangeIds": [
                "c1"
              ],
              "comments": [],
              "tours": []
            }

            """.ReplaceLineEndings("\n");

        Assert.Equal(expected, Encoding.UTF8.GetString(PrToolJson.WriteCanonical(Minimal)));
    }

    [Fact]
    public void Output_has_no_bom_no_cr_and_ends_with_one_lf()
    {
        byte[] bytes = PrToolJson.WriteCanonical(Minimal);

        Assert.False(bytes.AsSpan().StartsWith("﻿"u8), "No byte order mark.");
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.NotEqual((byte)'\n', bytes[^2]);
    }

    [Fact]
    public void Dollar_schema_is_written_first_when_present()
    {
        string text = Encoding.UTF8.GetString(PrToolJson.WriteCanonical(Minimal with { Schema = "../prstory.v1.schema.json" }));

        Assert.StartsWith("{\n  \"$schema\": \"../prstory.v1.schema.json\",\n  \"schemaVersion\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_is_escaped_minimally_and_control_characters_are_escaped()
    {
        PrStory story = Minimal with
        {
            Comments =
            [
                new Comment
                {
                    Id = "cm1",
                    Author = new Actor { Kind = ActorKind.Agent, Name = "tool" },
                    BodyMarkdown = "a<b>&'é中😀\"\\\n\t\u0001",
                    Links = [],
                },
            ],
        };

        string text = Encoding.UTF8.GetString(PrToolJson.WriteCanonical(story));

        // HTML-sensitive and BMP non-ASCII characters stay literal. JSON-required escapes are short
        // forms where they exist. Supplementary-plane characters (emoji) are written as surrogate
        // escapes by System.Text.Json; that is deterministic, so it is part of the canonical form.
        Assert.Contains("\"bodyMarkdown\": \"a<b>&'é中\\uD83D\\uDE00\\\"\\\\\\n\\t\\u0001\"", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 1_230_000, "2026-01-02T03:04:05.123Z")]
    [InlineData(0, 0, "2026-01-02T03:04:05Z")]
    [InlineData(-330, 0, "2026-01-02T03:04:05-05:30")]
    [InlineData(60, 1, "2026-01-02T03:04:05.0000001+01:00")]
    public void Timestamps_are_rfc3339_with_z_for_utc_and_trimmed_fractions(int offsetMinutes, long extraTicks, string expected)
    {
        var updatedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromMinutes(offsetMinutes)).AddTicks(extraTicks);
        var state = new ReviewState
        {
            SchemaVersion = "1.0",
            PrRef = Minimal.PrRef,
            Reviewer = new Actor { Kind = ActorKind.Human, Name = "example-reviewer" },
            ReviewedRanges = [],
            UpdatedAt = updatedAt,
        };

        string text = Encoding.UTF8.GetString(PrToolJson.WriteCanonical(state));

        Assert.Contains($"\"updatedAt\": \"{expected}\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Property_canonical_PrStory_output_is_a_fixed_point()
    {
        Generators.PrStoryGen.Sample(story =>
        {
            byte[] first = PrToolJson.WriteCanonical(story);
            byte[] second = PrToolJson.WriteCanonical(PrToolJson.ReadPrStory(first));

            Assert.Equal(first, second);
            Assert.DoesNotContain((byte)'\r', first);
        }, iter: 300);
    }

    [Fact]
    public void Property_canonical_ReviewState_output_is_a_fixed_point()
    {
        Generators.ReviewStateGen.Sample(state =>
        {
            byte[] first = PrToolJson.WriteCanonical(state);
            ReviewState read = PrToolJson.ReadReviewState(first);
            byte[] second = PrToolJson.WriteCanonical(read);

            Assert.Equal(first, second);
            Assert.Equal(state.UpdatedAt, read.UpdatedAt);
            Assert.Equal(state.UpdatedAt.Offset, read.UpdatedAt.Offset);
        }, iter: 300);
    }

    [Fact]
    public void Property_anchors_survive_a_round_trip_with_value_equality()
    {
        Generators.AnchorGen.Sample(anchor =>
        {
            PrStory story = Minimal with { Comments = [Comment(anchor)] };

            PrStory read = PrToolJson.ReadPrStory(PrToolJson.WriteCanonical(story));

            Assert.Equal(anchor, read.Comments[0].Anchor);
        }, iter: 300);

        static Comment Comment(Anchor anchor) => new()
        {
            Id = "cm1",
            Author = new Actor { Kind = ActorKind.Human, Name = "example-reviewer" },
            BodyMarkdown = "x",
            Anchor = anchor,
            Links = [],
        };
    }
}
