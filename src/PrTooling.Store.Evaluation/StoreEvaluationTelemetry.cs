using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PrTooling.Store.Evaluation;

/// <summary>
/// The assembly's one ActivitySource and one Meter, named after the assembly (ADR-0001 §6).
/// Libraries never configure exporters; only PrTooling.Cli does.
/// </summary>
public static class StoreEvaluationTelemetry
{
    public const string Name = "PrTooling.Store.Evaluation";

    internal static readonly ActivitySource Source = new(Name);

    internal static readonly Meter Meter = new(Name);
}
