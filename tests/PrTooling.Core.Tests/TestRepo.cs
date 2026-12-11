namespace PrTooling.Core.Tests;

/// <summary>Finds committed, synthetic repository files (docs/schema) from the test output folder.</summary>
internal static class TestRepo
{
    private static readonly Lazy<string> RootPath = new(() =>
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("PrTooling.slnx not found above the test output folder.");
    });

    public static string Root => RootPath.Value;

    public static string SchemaFile(string relative) => Path.Combine(Root, "docs", "schema", relative);

    public static byte[] ReadSchemaBytes(string relative) => File.ReadAllBytes(SchemaFile(relative));
}
