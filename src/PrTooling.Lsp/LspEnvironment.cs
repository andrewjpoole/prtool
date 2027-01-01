using System.Text.RegularExpressions;

namespace PrTooling.Lsp;

/// <summary>
/// The environment of a language server, build tool or restore child (docs/design/lsp.md, "Isolation" 2). It is built from nothing, not filtered from the parent:
/// a fixed PATH, an empty HOME and temporary directories under the session directory, the .NET and npm settings the tools need, and the few extras the caller names.
/// No token, key, cloud or agent variable can arrive, because no inherited variable is ever read. This does not stop the PR's code from reading files your account can read.
/// </summary>
public static partial class LspEnvironment
{
    /// <summary>Creates the session's private directories (owner-only on Unix) and returns the child environment.</summary>
    public static IReadOnlyDictionary<string, string> Build(string sessionDirectory, string path, string? dotnetRoot, IReadOnlyDictionary<string, string>? extra = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionDirectory);
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!Path.IsPathFullyQualified(sessionDirectory))
        {
            throw new ArgumentException("The session directory must be absolute.", nameof(sessionDirectory));
        }

        string home = Private(sessionDirectory, "home");
        string tmp = Private(sessionDirectory, "tmp");
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = path,
            ["HOME"] = home,
            ["USERPROFILE"] = home,
            ["TMPDIR"] = tmp,
            ["TMP"] = tmp,
            ["TEMP"] = tmp,
            ["XDG_CONFIG_HOME"] = Private(sessionDirectory, "xdg-config"),
            ["XDG_CACHE_HOME"] = Private(sessionDirectory, "xdg-cache"),
            ["XDG_DATA_HOME"] = Private(sessionDirectory, "xdg-data"),
            ["DOTNET_CLI_HOME"] = home,
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
            ["DOTNET_ROLL_FORWARD"] = "Major",
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["NUGET_PACKAGES"] = Private(sessionDirectory, "nuget"),
            ["npm_config_cache"] = Private(sessionDirectory, "npm"),
            ["npm_config_ignore_scripts"] = "true",
            ["npm_config_update_notifier"] = "false",
            ["npm_config_audit"] = "false",
            ["npm_config_fund"] = "false",
        };
        if (dotnetRoot is not null)
        {
            environment["DOTNET_ROOT"] = dotnetRoot;
        }

        foreach ((string name, string value) in extra ?? new Dictionary<string, string>())
        {
            if (SecretLikeName().IsMatch(name))
            {
                throw new ArgumentException("A secret-looking variable name cannot be passed to a language server.", nameof(extra));
            }

            environment[name] = value;
        }

        return environment;
    }

    /// <summary>True for names that look like credentials or identity (used as a guard, and by tests on the child's environment).</summary>
    public static bool IsSecretLike(string name) => SecretLikeName().IsMatch(name);

    private static string Private(string sessionDirectory, string name)
    {
        string directory = Path.Combine(sessionDirectory, name);
        if (OperatingSystem.IsWindows())
        {
            _ = Directory.CreateDirectory(directory);
        }
        else
        {
            _ = Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return directory;
    }

    [GeneratedRegex(@"(TOKEN|SECRET|PASSW|CREDENTIAL|APIKEY|API_KEY|PRIVATE|_KEY\z|\A(GH|GITHUB|AZURE|AWS|GOOGLE|GCP|SSH|GPG|NUGET_.*(AUTH|KEY)|ANTHROPIC|OPENAI)_|\ASSH|CLAUDE)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretLikeName();
}
