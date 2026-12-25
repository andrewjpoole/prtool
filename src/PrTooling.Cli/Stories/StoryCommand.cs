using System.CommandLine;
using PrTooling.Cli.Configuration;
using PrTooling.GitHub;

namespace PrTooling.Cli.Stories;

/// <summary>
/// <c>prtool story path &lt;owner/repo#n&gt;</c>: prints the absolute stories folder
/// <c>&lt;solution root&gt;/stories/&lt;owner&gt;/&lt;repo&gt;/&lt;n&gt;</c> for a PR and creates it owner-only (0700), so
/// the retro-author knows where to write its PrStory. The root is the canonical solution root, as for
/// the raw snapshot root, never the current directory; a symbolic link anywhere on the path is refused.
/// <c>stories/</c> is gitignored. Exit codes: 0 printed, 2 usage or refusal.
/// </summary>
internal static class StoryCommand
{
    public const string Name = "story";
    public const string PathName = "path";
    public const int UsageExitCode = 2;
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public static Command Create(CliHost host)
    {
        var pullRequest = new Argument<string>("pull-request") { Description = "owner/repo#n." };
        var path = new Command(PathName, "Print the stories folder for a PR, creating it owner-only. Exit 0 ok, 2 usage or refusal.");
        path.Arguments.Add(pullRequest);
        path.SetAction(parseResult => RunPath(host, parseResult.GetValue(pullRequest)!, parseResult.InvocationConfiguration.Output, parseResult.InvocationConfiguration.Error));

        var command = new Command(Name, "Commands for PrStory files.");
        command.Subcommands.Add(path);
        command.Subcommands.Add(StoryRenderCommand.Create(host));
        command.Subcommands.Add(StoryEditCommand.Create(host));
        return command;
    }

    internal static int RunPath(CliHost host, string pullRequestValue, TextWriter output, TextWriter error)
    {
        if (!PullRequestRef.TryParse(pullRequestValue, out PullRequestRef? pullRequest))
        {
            error.WriteLine($"error: '{LocalConfigException.Printable(pullRequestValue)}' is not a pull request reference; use owner/repo#n.");
            return UsageExitCode;
        }

        if (OperatingSystem.IsWindows())
        {
            error.WriteLine("error: story path supports macOS and Linux only (owner-only directory modes).");
            return UsageExitCode;
        }

        try
        {
            string? root = LocalConfigLoader.SolutionRoot(host.StartDirectory);
            if (root is null)
            {
                error.WriteLine($"error: no {LocalConfigLoader.SolutionFileName} at or above the prtool binary, so the stories root cannot be found.");
                return UsageExitCode;
            }

            string? canonicalRoot = PurgeCommand.RealPath(root);
            if (canonicalRoot is null)
            {
                error.WriteLine("error: the real path of the solution root cannot be read; nothing was created.");
                return UsageExitCode;
            }

            string current = canonicalRoot;
            foreach (string segment in new[]
            {
                "stories",
                pullRequest.Repository.Owner,
                pullRequest.Repository.Repo,
                pullRequest.Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            })
            {
                current += "/" + segment;
                if (File.Exists(current) || Directory.Exists(current))
                {
                    // Must be the real thing: a link or file at any level is refused.
                    string? real = PurgeCommand.RealPath(current);
                    if (!string.Equals(real, current, StringComparison.Ordinal) || !Directory.Exists(real))
                    {
                        error.WriteLine($"error: refused: {current} is not a real directory under the solution root (a link or a file); nothing was created.");
                        return UsageExitCode;
                    }

                    if ((File.GetUnixFileMode(current) & ~OwnerOnly) != 0)
                    {
                        File.SetUnixFileMode(current, OwnerOnly);
                    }
                }
                else
                {
                    Directory.CreateDirectory(current, OwnerOnly);
                }
            }

            output.WriteLine(current);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            error.WriteLine($"error: {ex.GetType().Name} creating the stories folder.");
            return UsageExitCode;
        }
    }
}
