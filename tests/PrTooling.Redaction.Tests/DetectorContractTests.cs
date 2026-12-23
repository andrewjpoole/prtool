using System.Reflection;

namespace PrTooling.Redaction.Tests;

/// <summary>WI-R2 contract: the detector-id constants and their closed list.</summary>
public sealed class DetectorContractTests
{
    [Fact]
    public void Every_detector_id_constant_is_in_the_list_once()
    {
        string[] constants = typeof(RedactionDetectorIds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(constants, RedactionDetectorIds.All.Order(StringComparer.Ordinal));
        Assert.Equal(constants.Length, constants.Distinct(StringComparer.Ordinal).Count());
        Assert.All(constants, c => Assert.Matches("^[a-z]+\\.[a-z0-9-]+$", c));
    }
}
