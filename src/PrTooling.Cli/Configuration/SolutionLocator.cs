namespace PrTooling.Cli.Configuration;

/// <summary>
/// Finds the prtool solution root (the nearest directory at or above the start directory that holds PrTooling.slnx), where
/// fixtures/raw, stories and reviews live,.
/// </summary>
public static class SolutionLocator
{
    public const string SolutionFileName = "PrTooling.slnx";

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
}
