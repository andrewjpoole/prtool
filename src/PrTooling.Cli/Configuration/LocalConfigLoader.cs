using System.Security.Cryptography;
using System.Text.Json;
using PrTooling.GitHub;

namespace PrTooling.Cli.Configuration;

/// <summary>
/// Loads prtool.local.json (ADR-0001 §2.1; threat model T-CR-8; M0-plan WI-05).
/// </summary>
/// <remarks>
/// <para>Location rule, in order:</para>
/// <list type="number">
/// <item>the absolute <c>--config</c> path, if given (the Cli makes a relative value absolute first);</item>
/// <item><c>prtool.local.json</c> in the prtool solution root: the nearest directory at or above
/// <c>startDirectory</c> (production: <c>AppContext.BaseDirectory</c>) that contains <c>PrTooling.slnx</c>;</item>
/// <item>otherwise fail closed and ask for <c>--config</c>.</item>
/// </list>
/// <para>There is no current-directory input, no <c>git rev-parse</c> and no environment variable.
/// Every failure throws <see cref="LocalConfigException"/> (exit code 2).</para>
/// </remarks>
public static class LocalConfigLoader
{
    public const string FileName = "prtool.local.json";
    public const string SolutionFileName = "PrTooling.slnx";

    /// <summary>The template values in prtool.example.json. The loader refuses them.</summary>
    public const string PlaceholderRepository = "your-org/your-repo";

    /// <param name="startDirectory">Where the solution-root search starts. Production passes AppContext.BaseDirectory.</param>
    /// <param name="configPath">The <c>--config</c> value, already absolute, or null.</param>
    /// <param name="requiredKeys">The keys this command uses; only these are validated and returned.</param>
    public static LocalConfig Load(string startDirectory, string? configPath, ConfigKeys requiredKeys)
    {
        ArgumentException.ThrowIfNullOrEmpty(startDirectory);
        if (requiredKeys == ConfigKeys.None)
        {
            throw new ArgumentException("A command that loads the configuration uses at least one key.", nameof(requiredKeys));
        }

        string path = configPath ?? SolutionRootFile(startDirectory);
        SecureConfigFile.Content content = SecureConfigFile.Read(path);
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(content.Bytes));
        return Parse(content.ResolvedPath, sha256, content.Bytes, requiredKeys);
    }

    /// <summary>Finds prtool.local.json in the nearest directory at or above the start directory holding PrTooling.slnx.</summary>
    internal static string SolutionRootFile(string startDirectory)
    {
        string? root = SolutionRoot(startDirectory);
        if (root is null)
        {
            throw new LocalConfigException(LocalConfigException.Format(
                null,
                null,
                $"no {SolutionFileName} at or above the prtool binary, so there is no default {FileName}; pass --config <path>"));
        }

        string file = Path.Combine(root, FileName);
        if (!File.Exists(file) && new FileInfo(file).LinkTarget is null)
        {
            throw new LocalConfigException(LocalConfigException.Format(
                file,
                null,
                $"the file does not exist; copy {LocalConfigException.ExampleFileName} to {FileName} in the prtool solution root and edit it, or pass --config <path>"));
        }

        return file;
    }

    /// <summary>The nearest directory at or above the start directory holding PrTooling.slnx, or null.</summary>
    internal static string? SolutionRoot(string startDirectory)
    {
        if (!Path.IsPathFullyQualified(startDirectory))
        {
            throw new ArgumentException("The start directory must be absolute.", nameof(startDirectory));
        }

        for (DirectoryInfo? directory = new(startDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, SolutionFileName)))
            {
                return directory.FullName;
            }
        }

        return null;
    }

    private static LocalConfig Parse(string path, string sha256, byte[] bytes, ConfigKeys requiredKeys)
    {
        ReadOnlyMemory<byte> json = bytes;
        if (json.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            json = json[3..];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 8,
            });
        }
        catch (JsonException)
        {
            throw Error(path, null, "the file is not valid JSON");
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw Error(path, null, "the file must hold one JSON object");
            }

            JsonElement? repositories = null;
            foreach (JsonProperty property in UniqueProperties(path, root, prefix: string.Empty))
            {
                switch (property.Name)
                {
                    case LocalConfig.AllowedRepositoriesKey:
                        repositories = property.Value;
                        break;
                    case LocalConfig.RemovedLlmKey:
                        throw Error(path, LocalConfig.RemovedLlmKey, "is no longer supported: prtool has no LLM client of its own; remove the llm section");
                    default:
                        throw UnknownKey(path, property.Name);
                }
            }

            IReadOnlyList<RepositoryName>? allowedRepositories = requiredKeys.HasFlag(ConfigKeys.AllowedRepositories)
                ? Repositories(path, repositories)
                : null;
            return new LocalConfig(path, sha256, requiredKeys, allowedRepositories);
        }
    }

    private static List<JsonProperty> UniqueProperties(string path, JsonElement element, string prefix)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var properties = new List<JsonProperty>();
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                throw Error(path, prefix + property.Name, "appears more than once");
            }

            properties.Add(property);
        }

        return properties;
    }

    private static List<RepositoryName> Repositories(string path, JsonElement? element)
    {
        const string key = LocalConfig.AllowedRepositoriesKey;
        var result = new List<RepositoryName>();
        foreach (string value in Strings(path, key, element, "owner/repo"))
        {
            if (string.Equals(value, PlaceholderRepository, StringComparison.OrdinalIgnoreCase))
            {
                throw Error(path, key, $"still holds the template placeholder '{PlaceholderRepository}'; replace it with your repository");
            }

            if (!RepositoryName.TryParse(value, out RepositoryName? repository))
            {
                throw Error(path, key, $"'{LocalConfigException.Printable(value)}' is not a valid owner/repo");
            }

            if (!result.Contains(repository))
            {
                result.Add(repository);
            }
        }

        return result;
    }

    private static List<string> Strings(string path, string key, JsonElement? element, string what)
    {
        if (element is null)
        {
            throw Error(path, key, $"is missing; this command needs a non-empty array of {what} values");
        }

        if (element.Value.ValueKind != JsonValueKind.Array)
        {
            throw Error(path, key, $"must be an array of {what} strings");
        }

        var values = new List<string>();
        foreach (JsonElement item in element.Value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw Error(path, key, $"must be an array of {what} strings");
            }

            values.Add(item.GetString()!);
        }

        if (values.Count == 0)
        {
            throw Error(path, key, $"is empty; this command needs at least one {what}");
        }

        return values;
    }

    private static LocalConfigException UnknownKey(string path, string key) =>
        Error(path, key, $"unknown key (allowed: {LocalConfig.AllowedRepositoriesKey})");

    private static LocalConfigException Error(string path, string? key, string problem) =>
        new(LocalConfigException.Format(path, key, problem));
}
