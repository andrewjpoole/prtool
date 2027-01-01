using Xunit.Sdk;

namespace PrTooling.Core.Tests.Validator;

/// <summary>
/// Runs several independent checks against one corpus case and reports every failing one by label,
/// so a single per-case test still says which property broke (well-formed, malformed flag, placeholders,
/// validator result, duplicate members, derivation).
/// </summary>
internal static class CaseChecks
{
    public static void RunAll(string caseName, params (string Label, Action Check)[] checks)
    {
        List<string> failures = [];
        foreach ((string label, Action check) in checks)
        {
            try
            {
                check();
            }
            catch (XunitException ex)
            {
                failures.Add($"  [{label}] {ex.Message.ReplaceLineEndings("\n  ")}");
            }
        }

        Assert.True(failures.Count == 0, $"Case '{caseName}' failed {failures.Count} check(s):\n{string.Join("\n", failures)}");
    }
}
