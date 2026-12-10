using System.Reflection;

namespace PrTooling.Architecture.Tests;

/// <summary>
/// ADR-0001 §4 and redaction-spec E2 / test 40 (reference clause): no public member of
/// PrTooling.Llm accepts string prompt content; prompt content enters only as RedactedText.
/// This also covers Scoring.Judge, whose only route to a model is the Llm public API.
/// </summary>
public sealed class LlmPublicSurfaceTests
{
    /// <summary>
    /// Members allowed to take a string-like parameter, as "Namespace.Type.Member". Each entry
    /// needs Elrond's and Faramir's review and must not carry prompt content. Empty in M0.
    /// </summary>
    private static readonly HashSet<string> Exceptions = new(StringComparer.Ordinal);

    /// <summary>Types that carry raw text into a model call.</summary>
    private static readonly HashSet<string> RawTextTypes = new(StringComparer.Ordinal)
    {
        "System.String",
        "System.Char[]",
        "System.ReadOnlySpan`1[System.Char]",
        "System.Span`1[System.Char]",
        "System.ReadOnlyMemory`1[System.Char]",
        "System.Memory`1[System.Char]",
        "Microsoft.Extensions.AI.ChatMessage",
        "Microsoft.Extensions.AI.AIContent",
        "Microsoft.Extensions.AI.TextContent",
    };

    [Fact]
    public void No_public_llm_member_accepts_raw_text()
    {
        ReferenceRuleTests.RequireProject(DependencyRules.Llm);

        string[] violations = RawTextEntryPoints(LoadedAssemblies.Load(DependencyRules.Llm))
            .Where(v => !Exceptions.Contains(v))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(violations.Length == 0, $"PrTooling.Llm accepts only RedactedText for prompt content (redaction-spec E2). Raw-text entry points: {string.Join("; ", violations)}");
    }

    [Fact]
    public void Detector_flags_raw_text_entry_points()
    {
        // Self-test against this assembly's probe type, so the rule cannot silently pass on a broken scan.
        string[] found = RawTextEntryPoints(typeof(LlmPublicSurfaceTests).Assembly)
            .Where(v => v.Contains(nameof(Probe), StringComparison.Ordinal))
            .ToArray();

        Assert.Contains(found, v => v.EndsWith(".Send(prompt)", StringComparison.Ordinal));
        Assert.Contains(found, v => v.EndsWith(".SendMany(prompts)", StringComparison.Ordinal));
        Assert.Contains(found, v => v.EndsWith(".SendSpan(prompt)", StringComparison.Ordinal));
        Assert.Contains(found, v => v.EndsWith(".Prompt.set", StringComparison.Ordinal));
        Assert.Contains(found, v => v.EndsWith(".PromptField", StringComparison.Ordinal));
        Assert.Contains(found, v => v.EndsWith(".ctor(prompt)", StringComparison.Ordinal));
        Assert.DoesNotContain(found, v => v.Contains("Internal", StringComparison.Ordinal));
    }

    internal static IEnumerable<string> RawTextEntryPoints(Assembly assembly)
    {
        foreach (Type type in assembly.GetExportedTypes())
        {
            const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            string typeName = type.FullName ?? type.Name;

            foreach (MethodBase method in type.GetMethods(Flags).Cast<MethodBase>().Concat(type.GetConstructors(Flags)))
            {
                if (!IsVisible(method))
                {
                    continue;
                }

                foreach (ParameterInfo parameter in method.GetParameters())
                {
                    if (!parameter.IsOut && CarriesRawText(parameter.ParameterType))
                    {
                        string member = method is ConstructorInfo ? "ctor" : method.Name;
                        yield return member.StartsWith("set_", StringComparison.Ordinal)
                            ? $"{typeName}.{member[4..]}.set"
                            : $"{typeName}.{member}({parameter.Name})";
                    }
                }
            }

            foreach (FieldInfo field in type.GetFields(Flags))
            {
                if ((field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly)
                    && !field.IsInitOnly && !field.IsLiteral && CarriesRawText(field.FieldType))
                {
                    yield return $"{typeName}.{field.Name}";
                }
            }
        }
    }

    private static bool IsVisible(MethodBase method) => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

    private static bool CarriesRawText(Type type)
    {
        if (type.IsByRef || type.IsPointer)
        {
            return CarriesRawText(type.GetElementType()!);
        }

        if (RawTextTypes.Contains(type.ToString()))
        {
            return true;
        }

        if (type.IsArray)
        {
            return CarriesRawText(type.GetElementType()!);
        }

        return type.IsGenericType && type.GetGenericArguments().Any(CarriesRawText);
    }

#pragma warning disable CA1034, CA1051, CA1822, CA1062, IDE0060 // Probe shapes are deliberate.
    public sealed class Probe
    {
        public Probe(string prompt) => Prompt = prompt;

        public string Prompt { get; set; }

        public string? PromptField;

        public void Send(string prompt) { }

        public void SendMany(IEnumerable<string> prompts) { }

        public void SendSpan(ReadOnlySpan<char> prompt) { }

        internal void InternalSend(string prompt) { }
    }
#pragma warning restore CA1034, CA1051, CA1822, CA1062, IDE0060
}
