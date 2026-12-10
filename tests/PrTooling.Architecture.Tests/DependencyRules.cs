namespace PrTooling.Architecture.Tests;

/// <summary>
/// ADR-0001 §4 as data. <see cref="AllowedDirect"/> is an allowlist of direct solution references
/// (null means any: the composition root). <see cref="ForbiddenTransitive"/> are the leak guards,
/// checked over the transitive closure of solution references.
/// </summary>
internal sealed record DependencyRule(
    string Project,
    IReadOnlySet<string>? AllowedDirect,
    IReadOnlySet<string> ForbiddenTransitive);

internal static class DependencyRules
{
    public const string Core = "PrTooling.Core";
    public const string Redaction = "PrTooling.Redaction";
    public const string GitHub = "PrTooling.GitHub";
    public const string Store = "PrTooling.Store";
    public const string StoreEvaluation = "PrTooling.Store.Evaluation";
    public const string Llm = "PrTooling.Llm";
    public const string Cli = "PrTooling.Cli";
    public const string Analysis = "PrTooling.Analysis";
    public const string Authoring = "PrTooling.Authoring";
    public const string WebApi = "PrTooling.Web.Api";
    public const string WebBlazor = "PrTooling.Web.Blazor";
    public const string Scoring = "PrTooling.Scoring";
    public const string ScoringJudge = "PrTooling.Scoring.Judge";

    /// <summary>
    /// Every project under src/ must have an entry here (fail closed). PrTooling.Analysis has no
    /// row in ADR-0001 §4 yet, so creating it fails the build until its rule is agreed and added.
    /// </summary>
    public static IReadOnlyDictionary<string, DependencyRule> All { get; } = new[]
    {
        Rule(Core, allowed: []),
        Rule(Redaction, allowed: []),
        Rule(GitHub, allowed: [Core, Redaction]),
        Rule(Store, allowed: [Core, Redaction], forbiddenTransitive: [StoreEvaluation]),
        Rule(StoreEvaluation, allowed: [Core, Store]),
        Rule(Llm, allowed: [Core, Redaction]),
        new DependencyRule(Cli, AllowedDirect: null, ForbiddenTransitive: Set()),

        // M1 projects. Their rules skip until the project exists.
        Rule(Authoring, allowed: [Core, Store, Llm, Redaction], forbiddenTransitive: [StoreEvaluation, ScoringJudge, Scoring, GitHub]),
        Rule(WebApi, allowed: [Core, Store, Analysis], forbiddenTransitive: [StoreEvaluation, ScoringJudge]),
        Rule(Scoring, allowed: [Core, Store, StoreEvaluation], forbiddenTransitive: [Llm, ScoringJudge]),
        Rule(ScoringJudge, allowed: [Core, Store, StoreEvaluation, Redaction, Llm], forbiddenTransitive: [Authoring, WebApi, Scoring, GitHub]),
        Rule(WebBlazor, allowed: []),
    }.ToDictionary(r => r.Project, StringComparer.Ordinal);

    /// <summary>Projects that only PrTooling.Cli may reference (ADR-0001 §4: Scoring.Judge).</summary>
    public static IReadOnlySet<string> CliOnly { get; } = Set(ScoringJudge);

    /// <summary>Pure, BCL-only projects (ADR-0001 §4).</summary>
    public static IReadOnlySet<string> BclOnly { get; } = Set(Core, Redaction);

    private static DependencyRule Rule(string project, string[] allowed, string[]? forbiddenTransitive = null) =>
        new(project, Set(allowed), Set(forbiddenTransitive ?? []));

    private static HashSet<string> Set(params string[] items) => new(items, StringComparer.Ordinal);
}
