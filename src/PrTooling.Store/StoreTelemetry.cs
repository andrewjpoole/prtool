using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PrTooling.Store;

/// <summary>
/// The assembly's one ActivitySource and one Meter, named after the assembly (ADR-0001 §6).
/// Libraries never configure exporters; only PrTooling.Cli does.
/// </summary>
public static class StoreTelemetry
{
    public const string Name = "PrTooling.Store";

    internal static readonly ActivitySource Source = new(Name);

    internal static readonly Meter Meter = new(Name);
}
