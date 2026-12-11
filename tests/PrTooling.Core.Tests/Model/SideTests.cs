using System.Text;
using PrTooling.Core.Diff;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Model;

/// <summary>WI-04 (iii), acceptance (e): Core has one public enum for schema <c>$defs/side</c>.</summary>
public sealed class SideTests
{
    [Fact]
    public void Core_has_exactly_one_public_enum_for_the_schema_side()
    {
        Type[] sideEnums =
        [
            .. typeof(Side).Assembly.GetExportedTypes()
                .Where(t => t.IsEnum && Enum.GetNames(t).Order(StringComparer.Ordinal).SequenceEqual(["Base", "Head"])),
        ];

        Assert.Equal([typeof(Side)], sideEnums);
        Assert.DoesNotContain(typeof(Side).Assembly.GetExportedTypes(), t => t.Name == "DiffSide");
    }

    [Fact]
    public void Diff_line_units_carry_the_model_side()
    {
        ParsedDiff diff = DiffParser.Parse("diff --git a/f b/f\n--- a/f\n+++ b/f\n@@ -1 +1 @@\n-x\n+y\n"u8).Diff!;

        Assert.Equal([Side.Base, Side.Head], diff.LineUnits.Select(u => u.Side));
        Assert.Equal(typeof(Side), typeof(LineUnit).GetProperty(nameof(LineUnit.Side))!.PropertyType);
    }

    [Fact]
    public void Hunk_span_refuses_an_undefined_side()
    {
        DiffHunk hunk = DiffParser.Parse(Encoding.UTF8.GetBytes("diff --git a/f b/f\n--- a/f\n+++ b/f\n@@ -1 +1 @@\n-x\n+y\n")).Diff!.Files[0].Hunks[0];

        Assert.Throws<ArgumentOutOfRangeException>(() => hunk.TryGetSpan((Side)2, out _, out _));
    }
}
