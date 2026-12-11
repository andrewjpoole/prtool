using System.Text;

namespace PrTooling.Core.Tests.Diff;

/// <summary>Locates the committed synthetic diff fixtures and the schema reference diff.</summary>
internal static class DiffTestData
{
    public static string Root { get; } = FindRoot();

    public static string FixtureDirectory => Path.Combine(Root, "fixtures", "synthetic", "diff");

    public static string ReferenceDiffPath => Path.Combine(Root, "docs", "schema", "examples", "prstory.example.diff");

    public static IEnumerable<string> FixtureNames =>
        Directory.EnumerateFiles(FixtureDirectory, "*.diff").Select(Path.GetFileName).Order(StringComparer.Ordinal)!;

    public static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(FixtureDirectory, name));

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>
    /// Independent count of '+'/'-' lines for acceptance (b): every line starting with '+' or '-',
    /// except a "--- " line directly followed by a "+++ " line (the file header pair). Fixtures
    /// avoid content lines that would look like such a pair.
    /// </summary>
    public static int CountPlusMinusLines(byte[] diff)
    {
        string[] lines = Encoding.UTF8.GetString(diff).Split('\n');
        int count = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("--- ", StringComparison.Ordinal) && i + 1 < lines.Length && lines[i + 1].StartsWith("+++ ", StringComparison.Ordinal))
            {
                i++;
                continue;
            }

            if (lines[i].StartsWith('+') || lines[i].StartsWith('-'))
            {
                count++;
            }
        }

        return count;
    }

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (PrTooling.slnx) not found above the test output directory.");
    }
}
