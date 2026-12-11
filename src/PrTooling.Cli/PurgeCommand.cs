using System.CommandLine;
using PrTooling.Cli.Configuration;

namespace PrTooling.Cli;

/// <summary>
/// <c>prtool purge</c>: deletes <c>fixtures/raw/</c> and <c>.prtool/</c> in the prtool solution root,
/// after the user types the confirmation word (M0-plan WI-06 "Also"; threat model §1.1 item 7,
/// T-PII-2, T-EG-5). That covers raw snapshots, the git-fallback repositories under
/// <c>.prtool/git/</c> (which hold two commit objects with emails) and <c>.prtool/redaction.key</c>.
/// <list type="bullet">
/// <item>The root is the nearest directory above the prtool binary that holds PrTooling.slnx,
/// never the current directory.</item>
/// <item>If either target is a symbolic link, or not a directory, nothing is deleted: the user
/// removes the link target themselves.</item>
/// <item>Anything other than the exact confirmation word (including end of input) deletes nothing.
/// There is no flag that skips the confirmation.</item>
/// <item>Recursive deletion removes links inside the targets without following them.</item>
/// </list>
/// Exit codes: 0 deleted or nothing to delete, 1 not confirmed, 2 refused or failed.
/// </summary>
internal static class PurgeCommand
{
    public const string ConfirmationWord = "purge";
    public const int NotConfirmedExitCode = 1;
    public const int RefusedExitCode = 2;

    public static Command Create(CliHost host)
    {
        var command = new Command("purge", "Delete fixtures/raw/ and .prtool/ (raw snapshots, git-fallback repositories, redaction key) after confirmation.");
        command.SetAction(parseResult => Run(host, parseResult.InvocationConfiguration.Output, parseResult.InvocationConfiguration.Error));
        return command;
    }

    internal static int Run(CliHost host, TextWriter output, TextWriter error)
    {
        string? root = LocalConfigLoader.SolutionRoot(host.StartDirectory);
        if (root is null)
        {
            error.WriteLine($"error: no {LocalConfigLoader.SolutionFileName} at or above the prtool binary, so there is nothing to purge.");
            return RefusedExitCode;
        }

        string[] targets = [Path.Combine(root, "fixtures", "raw"), Path.Combine(root, ".prtool")];
        var existing = new List<string>();
        foreach (string target in targets)
        {
            var info = new DirectoryInfo(target);
            if (info.LinkTarget is not null)
            {
                error.WriteLine($"error: refused: {target} is a symbolic link; nothing was deleted. Remove the link and its target yourself.");
                return RefusedExitCode;
            }

            if (File.Exists(target))
            {
                error.WriteLine($"error: refused: {target} is a file, not a directory; nothing was deleted.");
                return RefusedExitCode;
            }

            if (info.Exists)
            {
                existing.Add(target);
            }
        }

        if (existing.Count == 0)
        {
            output.WriteLine("Nothing to purge.");
            return 0;
        }

        output.WriteLine("This permanently deletes:");
        foreach (string target in existing)
        {
            output.WriteLine("  " + target);
        }

        output.Write($"Type '{ConfirmationWord}' to delete them: ");
        output.Flush();
        string? answer = host.Input.ReadLine();
        output.WriteLine();
        if (!string.Equals(answer?.Trim(), ConfirmationWord, StringComparison.Ordinal))
        {
            output.WriteLine("Not confirmed. Nothing was deleted.");
            return NotConfirmedExitCode;
        }

        foreach (string target in existing)
        {
            try
            {
                Directory.Delete(target, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"error: could not delete {target} completely: {ex.GetType().Name}. Check its permissions and run purge again.");
                return RefusedExitCode;
            }

            output.WriteLine("Deleted " + target);
        }

        return 0;
    }
}
