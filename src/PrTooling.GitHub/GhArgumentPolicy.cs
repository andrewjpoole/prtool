using System.Text.RegularExpressions;

namespace PrTooling.GitHub;

/// <summary>
/// The gh allowlist (threat model T-CR-3; M0-plan WI-05): read-only shapes, plus the closed set of comment read and write shapes
/// that take JSON on stdin (<see cref="GhWriteShapes"/>). Every gh argument list is
/// checked here immediately before the process starts, including the ones the typed
/// <see cref="GhClient"/> methods build. Anything not explicitly allowed is refused.
/// </summary>
/// <remarks>
/// Allowed shapes (flags may follow the positional argument in any order; <c>--flag=value</c>
/// forms are not accepted):
/// <list type="bullet">
/// <item><c>--version</c></item>
/// <item><c>auth status [--hostname github.com]</c> (never <c>--show-token</c>, never <c>auth token</c>)</item>
/// <item><c>pr view &lt;n&gt; --repo &lt;owner/repo&gt; [--json &lt;fields&gt;]</c></item>
/// <item><c>api repos/&lt;owner&gt;/&lt;repo&gt;[/path][?query] --method GET [--paginate]</c></item>
/// <item>The two <see cref="GhContextRead"/> shapes (a contents read at a pinned sha, and the default-branch head),
/// which are exact argument lists.</item>
/// </list>
/// The repository in <c>--repo</c> or in any other api endpoint must be a valid <c>owner/repo</c> (there is no allowlist; docs/safety.md).
/// </remarks>
public static partial class GhArgumentPolicy
{
    public const string GitHubHost = "github.com";

    private const int MaxArguments = 16;
    private const int MaxArgumentLength = 512;

    /// <summary>Returns null when the argument list is allowed (it takes no input), otherwise a one-line reason.</summary>
    public static string? Check(IReadOnlyList<string> arguments) => Check(arguments, null);

    /// <summary>
    /// As <see cref="Check(IReadOnlyList{string})"/>, with the stdin text the call would send. Input is allowed only for the
    /// <see cref="GhWriteShapes"/> shapes, and those shapes require it.
    /// </summary>
    public static string? Check(IReadOnlyList<string> arguments, string? standardInput)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0)
        {
            return "an empty gh command is not allowed";
        }

        if (arguments.Count > MaxArguments)
        {
            return "too many gh arguments";
        }

        bool contextShape = GhContextRead.HasShape(arguments);
        int maxArgumentLength = contextShape ? GhContextRead.MaxArgumentLength : MaxArgumentLength;
        foreach (string argument in arguments)
        {
            if (argument is null || argument.Length > maxArgumentLength || argument.Any(char.IsControl))
            {
                return "a gh argument is too long or contains control characters";
            }
        }

        if (GhWriteShapes.HasShape(arguments))
        {
            return GhWriteShapes.Check(arguments, standardInput);
        }

        if (standardInput is not null)
        {
            return "this gh command does not take input";
        }

        return (arguments[0], arguments.Count > 1 ? arguments[1] : null) switch
        {
            ("--version", _) => arguments.Count == 1 ? null : "'gh --version' takes no other arguments",
            ("auth", "status") => CheckAuthStatus(arguments),
            ("pr", "view") => CheckPr(arguments),
            ("api", _) when contextShape => GhContextRead.Check(arguments),
            ("api", _) => CheckApi(arguments),
            _ => $"'{Describe(arguments)}' is not a read-only gh subcommand prtool allows",
        };
    }

    /// <summary>The subcommand for telemetry: never arguments, values or content.</summary>
    public static string Subcommand(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments.Count switch
        {
            0 => "none",
            _ when arguments[0] == "--version" => "version",
            _ when arguments[0] == "api" => "api",
            _ when arguments.Count > 1 && arguments[0] is "auth" or "pr" && arguments[1] is "status" or "view" =>
                $"{arguments[0]} {arguments[1]}",
            _ => "refused",
        };
    }

    private static string? CheckAuthStatus(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 2)
        {
            return null;
        }

        if (arguments.Count == 4 && arguments[2] == "--hostname" && arguments[3] == GitHubHost)
        {
            return null;
        }

        return $"'gh auth status' allows only '--hostname {GitHubHost}' (never --show-token)";
    }

    private static string? CheckPr(IReadOnlyList<string> arguments)
    {
        string verb = $"gh pr {arguments[1]}";
        string? number = null;
        string? repository = null;
        bool json = false;

        for (int i = 2; i < arguments.Count; i++)
        {
            string argument = arguments[i];
            switch (argument)
            {
                case "--repo" or "-R" when repository is null && i + 1 < arguments.Count:
                    repository = arguments[++i];
                    break;
                case "--json" when !json && i + 1 < arguments.Count:
                    if (!JsonFieldsPattern().IsMatch(arguments[++i]))
                    {
                        return $"'{verb} --json' takes a comma-separated list of field names";
                    }

                    json = true;
                    break;
                default:
                    if (argument.StartsWith('-'))
                    {
                        return $"'{verb}' does not allow '{Truncate(argument)}'";
                    }

                    if (number is not null)
                    {
                        return $"'{verb}' takes exactly one pull request number";
                    }

                    number = argument;
                    break;
            }
        }

        if (number is null || !PositiveNumberPattern().IsMatch(number))
        {
            // A URL or branch name could name another repository, so only a number is accepted.
            return $"'{verb}' needs a pull request number (not a URL or branch)";
        }

        return CheckRepository(verb, repository);
    }

    private static string? CheckApi(IReadOnlyList<string> arguments)
    {
        string? endpoint = null;
        bool methodGet = false;
        bool paginate = false;

        for (int i = 1; i < arguments.Count; i++)
        {
            string argument = arguments[i];
            switch (argument)
            {
                case "--method" or "-X":
                    if (i + 1 >= arguments.Count || arguments[i + 1] != "GET")
                    {
                        return "'gh api' allows only --method GET";
                    }

                    if (methodGet)
                    {
                        return "'gh api' takes --method once";
                    }

                    methodGet = true;
                    i++;
                    break;
                case "--paginate" when !paginate:
                    paginate = true;
                    break;
                default:
                    if (argument.StartsWith('-'))
                    {
                        // Covers -X/--method with a joined value, -f/-F/--field/--raw-field,
                        // --input, -H/--header, --hostname, --preview and every other flag.
                        return $"'gh api' does not allow '{Truncate(argument)}'";
                    }

                    if (endpoint is not null)
                    {
                        return "'gh api' takes exactly one endpoint";
                    }

                    endpoint = argument;
                    break;
            }
        }

        if (!methodGet)
        {
            return "'gh api' must state --method GET explicitly";
        }

        if (endpoint is null)
        {
            return "'gh api' needs an endpoint";
        }

        if (string.Equals(endpoint, "graphql", StringComparison.OrdinalIgnoreCase)
            || endpoint.Contains("graphql", StringComparison.OrdinalIgnoreCase))
        {
            return "'gh api graphql' is not allowed";
        }

        Match match = ApiEndpointPattern().Match(endpoint);
        if (!match.Success)
        {
            // Refuses absolute URLs (another host), a leading slash, {owner}/{repo} placeholders
            // (gh fills them from the current directory's git remote) and anything outside repos/.
            return "'gh api' allows only repos/<owner>/<repo>[/path] endpoints on github.com";
        }

        string path = match.Groups["path"].Value;
        if (path.Split('/').Any(segment => segment is "." or ".."))
        {
            return "'gh api' endpoint must not contain '.' or '..' segments";
        }

        return CheckRepository("gh api", $"{match.Groups["owner"].Value}/{match.Groups["repo"].Value}");
    }

    private static string? CheckRepository(string verb, string? value)
    {
        if (value is null)
        {
            return $"'{verb}' needs --repo <owner/repo>";
        }

        if (!RepositoryName.TryParse(value, out _))
        {
            return $"'{verb}': '{Truncate(value)}' is not a valid owner/repo";
        }

        return null;
    }

    private static string Describe(IReadOnlyList<string> arguments) =>
        Truncate(string.Join(' ', arguments.Take(2)));

    private static string Truncate(string value) => value.Length <= 40 ? value : value[..40] + "...";

    [GeneratedRegex(@"^[1-9][0-9]{0,9}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PositiveNumberPattern();

    [GeneratedRegex(@"^[A-Za-z]+(?:,[A-Za-z]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex JsonFieldsPattern();

    [GeneratedRegex(
        @"^repos/(?<owner>[A-Za-z0-9-]+)/(?<repo>[A-Za-z0-9._-]+)(?<path>(?:/[A-Za-z0-9._~-]+)*)(?:\?[A-Za-z0-9._~=&-]*)?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex ApiEndpointPattern();
}
