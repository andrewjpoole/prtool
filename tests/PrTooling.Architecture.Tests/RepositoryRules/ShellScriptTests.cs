using System.Text.RegularExpressions;

namespace PrTooling.Architecture.Tests.RepositoryRules;

/// <summary>
/// Repository-safety scripts under eng/ must not define a shell function whose name shadows a command.
/// Regression guard: eng/gitleaks.sh once defined install(), so its own call to install(1) recursed into
/// the function and re-downloaded the gitleaks release roughly every second until it was killed.
/// </summary>
public sealed partial class ShellScriptTests
{
    // Commands the eng/ scripts call (or are likely to), plus shell builtins and keywords. Checked even when
    // the command is not installed on the machine running the tests.
    private static readonly HashSet<string> KnownCommands = new(StringComparer.Ordinal)
    {
        "install", "curl", "wget", "tar", "git", "mktemp", "chmod", "chown", "mkdir", "rm", "cp", "mv", "ln",
        "cut", "uname", "shasum", "sha256sum", "cat", "grep", "sed", "awk", "find", "sort", "xargs", "tr",
        "head", "tail", "dirname", "basename", "realpath", "readlink", "env", "touch", "dotnet", "gitleaks",
        "echo", "printf", "test", "command", "type", "exit", "return", "set", "unset", "trap", "source",
        "local", "read", "cd", "pwd", "exec", "eval", "export", "shift", "true", "false", "time", "wait",
    };

    private static readonly string[] PathDirectories = ["/bin", "/usr/bin", "/usr/local/bin", "/sbin", "/usr/sbin"];

    public static TheoryData<string> EngScripts()
    {
        var data = new TheoryData<string>();
        foreach (string path in Directory.GetFiles(Path.Combine(RepoLayout.Root, "eng"), "*.sh").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(path));
        }

        return data;
    }

    [Fact]
    public void Eng_scripts_exist()
    {
        Assert.NotEmpty(EngScripts());
    }

    [Theory]
    [MemberData(nameof(EngScripts))]
    public void No_function_shadows_a_command(string script)
    {
        string text = File.ReadAllText(Path.Combine(RepoLayout.Root, "eng", script));

        string[] shadowing = FunctionNames(text).Where(ShadowsACommand).ToArray();

        Assert.True(shadowing.Length == 0, $"eng/{script} defines function(s) that shadow a command: {string.Join(", ", shadowing)}. Rename them (for example do_<name>).");
    }

    [Theory]
    [InlineData("install() {\n  install -m 0755 a b\n}\n", "install")]
    [InlineData("  function curl {\n  :\n}\n", "curl")]
    [InlineData("tar ()\n{\n  :\n}\n", "tar")]
    [InlineData("function git() { :; }\n", "git")]
    public void Detector_flags_a_shadowing_function(string script, string expected)
    {
        Assert.Contains(expected, FunctionNames(script).Where(ShadowsACommand));
    }

    [Fact]
    public void Detector_ignores_calls_and_safe_names()
    {
        const string Script = "do_install() {\n  command install -m 0755 a b\n}\ncase x in\n  install) do_install ;;\nesac\n";

        Assert.Equal(["do_install"], FunctionNames(Script));
        Assert.DoesNotContain("do_install", FunctionNames(Script).Where(ShadowsACommand));
    }

    private static IEnumerable<string> FunctionNames(string script) =>
        FunctionDefinition().Matches(script).Select(m => m.Groups["name"].Value).Distinct(StringComparer.Ordinal);

    private static bool ShadowsACommand(string name) =>
        KnownCommands.Contains(name) || PathDirectories.Any(dir => File.Exists(Path.Combine(dir, name)));

    // "name() {", "name ()", "function name {", "function name() {". Excludes case patterns such as "install)".
    [GeneratedRegex(@"^[ \t]*(?:function[ \t]+(?<name>[A-Za-z_][\w-]*)[ \t]*(?:\(\))?|(?<name>[A-Za-z_][\w-]*)[ \t]*\(\))[ \t]*(?:\{|$)", RegexOptions.Multiline)]
    private static partial Regex FunctionDefinition();
}
