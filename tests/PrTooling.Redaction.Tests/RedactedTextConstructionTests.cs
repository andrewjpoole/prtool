using System.Reflection;
using System.Runtime.CompilerServices;

namespace PrTooling.Redaction.Tests;

/// <summary>
/// redaction-spec §8 case 40, construction clauses (accepted under WI-R1, R3-3): <c>RedactedText</c>
/// is declared in PrTooling.Redaction, is a sealed non-record class, and has no public, protected
/// or <c>init</c> member that sets its text. The "declared only in PrTooling.Redaction" scan over
/// every src assembly is in PrTooling.Architecture.Tests (RedactionBoundaryTests).
/// </summary>
public sealed class RedactedTextConstructionTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type Subject = typeof(RedactedText);

    private static bool IsExternallyVisible(MethodBase m) => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly;

    [Fact]
    public void Is_declared_in_the_redaction_assembly()
    {
        Assert.Equal("PrTooling.Redaction", Subject.Assembly.GetName().Name);
        Assert.Equal("PrTooling.Redaction", Subject.Namespace);
    }

    [Fact]
    public void Is_a_sealed_class_not_a_struct()
    {
        Assert.True(Subject.IsClass);
        Assert.False(Subject.IsValueType);
        Assert.True(Subject.IsSealed);
    }

    [Fact]
    public void Is_not_a_record()
    {
        // Records compile a clone method (used by `with`) and an EqualityContract property.
        Assert.Null(Subject.GetMethod("<Clone>$", All));
        Assert.Null(Subject.GetProperty("EqualityContract", All));
    }

    [Fact]
    public void Has_no_public_or_protected_constructor()
    {
        ConstructorInfo[] constructors = Subject.GetConstructors(All).Where(c => !c.IsStatic).ToArray();

        Assert.NotEmpty(constructors);
        Assert.All(constructors, c => Assert.False(IsExternallyVisible(c), $"constructor {c} is externally visible"));
        Assert.All(constructors, c => Assert.True(c.IsAssembly, $"constructor {c} must be internal"));
    }

    [Fact]
    public void Has_no_public_protected_or_init_setter_and_no_visible_field()
    {
        foreach (PropertyInfo property in Subject.GetProperties(All))
        {
            MethodInfo? setter = property.SetMethod;
            Assert.True(setter is null, $"{property.Name} has a setter");
        }

        Assert.DoesNotContain(Subject.GetFields(All), f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly || !f.IsInitOnly);
    }

    [Fact]
    public void Has_no_conversion_operators()
    {
        Assert.DoesNotContain(Subject.GetMethods(All), m => m.Name is "op_Implicit" or "op_Explicit");
    }

    [Fact]
    public void Exposes_only_read_members()
    {
        string[] visible = Subject.GetMethods(All)
            .Where(IsExternallyVisible)
            .Select(m => m.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["ToString", "get_PolicyVersion", "get_Records", "get_Text"], visible);
    }

    [Fact]
    public void Has_no_serialisation_hooks()
    {
        IEnumerable<object> attributes = Subject.GetCustomAttributes(inherit: false)
            .Concat(Subject.GetConstructors(All).SelectMany(c => c.GetCustomAttributes(inherit: false)));

        Assert.DoesNotContain(attributes, a => a.GetType().Name.Contains("Json", StringComparison.Ordinal) || a.GetType().Name.Contains("Serializ", StringComparison.Ordinal));
        Assert.DoesNotContain(Subject.GetInterfaces(), i => i.Name.Contains("Serializ", StringComparison.Ordinal));
    }

    [Fact]
    public void Redaction_assembly_grants_internals_only_to_its_test_project()
    {
        string[] friends = Subject.Assembly.GetCustomAttributes<InternalsVisibleToAttribute>().Select(a => a.AssemblyName).ToArray();
        Assert.Equal(["PrTooling.Redaction.Tests"], friends);
    }
}
