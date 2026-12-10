namespace PrTooling.Redaction.Tests;

public sealed class TelemetryNamingTests
{
    [Fact]
    public void ActivitySource_and_meter_are_named_after_the_assembly()
    {
        // ADR-0001 §6: one ActivitySource and one Meter per library, named after its assembly.
        Assert.Equal(RedactionTelemetry.Name, typeof(RedactionTelemetry).Assembly.GetName().Name);
    }
}
