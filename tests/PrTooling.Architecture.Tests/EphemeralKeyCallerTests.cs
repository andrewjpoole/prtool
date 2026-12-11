using System.Collections.Frozen;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using PrTooling.Redaction;

namespace PrTooling.Architecture.Tests;

/// <summary>
/// Faramir WI-R1 A4, M0-plan WI-08 and WI-07s-a: outside test projects, only the <c>llm ping</c> command
/// calls <see cref="RedactionKey.CreateEphemeral"/> (an ephemeral key breaks placeholder-id stability).
/// Checked on the compiled IL of every src assembly (call, callvirt, ldftn, ldvirtftn, ldtoken), so
/// lambdas, async state machines and method groups are attributed to their enclosing type.
/// Not covered: invocation by reflection over a string name (WI-07s-a's test covers reflection on
/// Redactor; see the WI-08 mutation table). WI-07s-a folds this rule into its architecture test.
/// </summary>
public sealed class EphemeralKeyCallerTests
{
    /// <summary>The only allowed caller (with its nested compiler-generated types).</summary>
    private const string AllowedCaller = "PrTooling.Cli.LlmPingCommand";

    private static readonly IlTarget Target = new("PrTooling.Redaction", nameof(RedactionKey), nameof(RedactionKey.CreateEphemeral));

    [Fact]
    public void Only_llm_ping_calls_CreateEphemeral()
    {
        string[] violations = RepoLayout.SrcProjects.Keys
            .Order(StringComparer.Ordinal)
            .SelectMany(p => Callers(LoadedAssemblies.BuildOutputPath(p)).Select(c => $"{p}: {c}"))
            .Where(c => !IsAllowed(c))
            .ToArray();

        Assert.True(violations.Length == 0, $"Only {AllowedCaller} may call RedactionKey.CreateEphemeral(). Other callers: {string.Join("; ", violations)}");
    }

    [Fact]
    public void The_allowed_caller_is_found_so_the_scan_works_on_the_cli()
    {
        string[] cli = Callers(LoadedAssemblies.BuildOutputPath(DependencyRules.Cli)).ToArray();

        Assert.Contains(cli, c => c.StartsWith(AllowedCaller, StringComparison.Ordinal));
    }

    [Fact]
    public void The_scan_finds_direct_calls_lambdas_async_bodies_and_method_groups()
    {
        string[] found = Callers(typeof(EphemeralKeyCallerTests).Assembly.Location)
            .Where(c => c.Contains(nameof(EphemeralProbe), StringComparison.Ordinal))
            .ToArray();

        Assert.Contains(found, c => c.EndsWith("::Direct", StringComparison.Ordinal));
        Assert.Contains(found, c => c.EndsWith("::MethodGroup", StringComparison.Ordinal));
        Assert.Contains(found, c => c.Contains("<Lambda>", StringComparison.Ordinal));
        Assert.Contains(found, c => c.Contains("<AsyncBody>", StringComparison.Ordinal));
        Assert.DoesNotContain(found, c => c.EndsWith("::Unrelated", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("PrTooling.Cli: PrTooling.Cli.LlmPingCommand::RunAsync", true)]
    [InlineData("PrTooling.Cli: PrTooling.Cli.LlmPingCommand/<RunAsync>d__4::MoveNext", true)]
    [InlineData("PrTooling.Cli: PrTooling.Cli.LlmPingCommandHelper::Run", false)]
    [InlineData("PrTooling.Cli: PrTooling.Cli.CheckCommand::RunAsync", false)]
    [InlineData("PrTooling.Llm: PrTooling.Cli.LlmPingCommand::RunAsync", false)]
    public void Only_the_ping_command_type_in_the_cli_is_allowed(string caller, bool expected) => Assert.Equal(expected, IsAllowed(caller));

    private static bool IsAllowed(string caller) =>
        caller.StartsWith($"{DependencyRules.Cli}: {AllowedCaller}::", StringComparison.Ordinal)
        || caller.StartsWith($"{DependencyRules.Cli}: {AllowedCaller}/", StringComparison.Ordinal);

    /// <summary>"Namespace.Type[/Nested]::Method" for every method body that references the target.</summary>
    internal static IEnumerable<string> Callers(string assemblyPath) => Callers(assemblyPath, Target);

    /// <summary>"Namespace.Type[/Nested]::Method" for every method body that references <paramref name="target"/>.</summary>
    internal static IEnumerable<string> Callers(string assemblyPath, IlTarget target)
    {
        using FileStream stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        HashSet<int> targets = TargetTokens(reader, target);
        if (targets.Count == 0)
        {
            return [];
        }

        var callers = new List<string>();
        foreach (TypeDefinitionHandle typeHandle in reader.TypeDefinitions)
        {
            TypeDefinition type = reader.GetTypeDefinition(typeHandle);
            foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
            {
                MethodDefinition method = reader.GetMethodDefinition(methodHandle);
                string name = $"{TypeName(reader, typeHandle)}::{reader.GetString(method.Name)}";
                if (method.RelativeVirtualAddress != 0 && References(pe.GetMethodBody(method.RelativeVirtualAddress), targets, name))
                {
                    callers.Add(name);
                }
            }
        }

        return callers;
    }

    private static HashSet<int> TargetTokens(MetadataReader reader, IlTarget target)
    {
        var tokens = new HashSet<int>();
        foreach (MemberReferenceHandle handle in reader.MemberReferences)
        {
            MemberReference member = reader.GetMemberReference(handle);
            if (!reader.StringComparer.Equals(member.Name, target.Member))
            {
                continue;
            }

            if (target.Type is null)
            {
                tokens.Add(MetadataTokens.GetToken(handle));
            }
            else if (member.Parent.Kind == HandleKind.TypeReference)
            {
                TypeReference parent = reader.GetTypeReference((TypeReferenceHandle)member.Parent);
                if (reader.StringComparer.Equals(parent.Namespace, target.Namespace!) && reader.StringComparer.Equals(parent.Name, target.Type))
                {
                    tokens.Add(MetadataTokens.GetToken(handle));
                }
            }
        }

        foreach (TypeDefinitionHandle typeHandle in reader.TypeDefinitions)
        {
            TypeDefinition type = reader.GetTypeDefinition(typeHandle);
            if (target.Type is null
                || (reader.StringComparer.Equals(type.Namespace, target.Namespace!) && reader.StringComparer.Equals(type.Name, target.Type)))
            {
                foreach (MethodDefinitionHandle methodHandle in type.GetMethods())
                {
                    if (reader.StringComparer.Equals(reader.GetMethodDefinition(methodHandle).Name, target.Member))
                    {
                        tokens.Add(MetadataTokens.GetToken(methodHandle));
                    }
                }
            }
        }

        return tokens;
    }

    private static bool References(MethodBodyBlock body, HashSet<int> targets, string method)
    {
        BlobReader il = body.GetILReader();
        while (il.RemainingBytes > 0)
        {
            ushort value = il.ReadByte();
            if (value == 0xFE)
            {
                value = (ushort)(0xFE00 | il.ReadByte());
            }

            if (!OperandTypes.TryGetValue(value, out OperandType operand))
            {
                throw new InvalidOperationException($"Unknown IL opcode 0x{value:X4} at offset {il.Offset} in {method}; the scan fails closed.");
            }

            switch (operand)
            {
                case OperandType.InlineMethod or OperandType.InlineTok:
                    if (targets.Contains(il.ReadInt32()))
                    {
                        return true;
                    }

                    break;
                case OperandType.InlineSwitch:
                    // Read the count first: "il.Offset += 4 * il.ReadInt32()" reads Offset before the count is consumed.
                    int count = il.ReadInt32();
                    il.Offset += 4 * count;
                    break;
                default:
                    il.Offset += OperandSize(operand);
                    break;
            }
        }

        return false;
    }

    private static int OperandSize(OperandType operand) => operand switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        _ => 4,
    };

    private static readonly FrozenDictionary<ushort, OperandType> OperandTypes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToFrozenDictionary(o => (ushort)o.Value, o => o.OperandType);

    private static string TypeName(MetadataReader reader, TypeDefinitionHandle handle)
    {
        TypeDefinition type = reader.GetTypeDefinition(handle);
        string name = reader.GetString(type.Name);
        TypeDefinitionHandle declaring = type.GetDeclaringType();
        return declaring.IsNil
            ? $"{reader.GetString(type.Namespace)}.{name}"
            : $"{TypeName(reader, declaring)}/{name}";
    }
}

/// <summary>
/// A member the IL scan looks for. <see cref="Member"/> is the metadata name (a property getter is
/// <c>get_Name</c>). With a null <see cref="Type"/>, any member of that name on any type matches.
/// </summary>
internal sealed record IlTarget(string? Namespace, string? Type, string Member);

#pragma warning disable CA1812, CA1822 // Probe shapes exist only to be scanned.
/// <summary>Self-test shapes for <see cref="EphemeralKeyCallerTests.Callers(string)"/>. Never run.</summary>
internal sealed class EphemeralProbe
{
    public RedactionKey Direct() => RedactionKey.CreateEphemeral();

    public Func<RedactionKey> MethodGroup() => RedactionKey.CreateEphemeral;

    public Func<RedactionKey> Lambda() => () => RedactionKey.CreateEphemeral();

    public async Task<RedactionKey> AsyncBody()
    {
        await Task.Yield();
        return RedactionKey.CreateEphemeral();
    }

    public RedactionKey Unrelated() => RedactionKey.FromBytes(new byte[RedactionKey.KeySizeBytes]);
}

#pragma warning restore CA1812, CA1822
