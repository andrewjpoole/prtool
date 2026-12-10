using System.Text.Json;

namespace PrTooling.Architecture.Tests.RepositoryRules;

/// <summary>M0-plan WI-01 (b), (e) and ADR-0001 §3, §5: SDK pin, CPM and lock files.</summary>
public sealed class PackageManagementTests
{
    public static TheoryData<string> AllProjects { get; } =
        new(RepoLayout.SrcProjects.Values.Concat(RepoLayout.TestProjects.Values).Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(AllProjects))]
    public void No_package_versions_in_project_files(string projectPath)
    {
        string[] offenders = RepoLayout.Elements(projectPath, "PackageReference")
            .Where(e => e.Attribute("Version") is not null || e.Attribute("VersionOverride") is not null
                || e.Elements().Any(c => c.Name.LocalName is "Version" or "VersionOverride"))
            .Select(e => (string?)e.Attribute("Include") ?? "?")
            .ToArray();

        Assert.True(offenders.Length == 0, $"{Path.GetFileName(projectPath)} sets package versions: {string.Join(", ", offenders)}. Use Directory.Packages.props.");
    }

    [Theory]
    [MemberData(nameof(AllProjects))]
    public void Every_project_has_a_lock_file(string projectPath)
    {
        string lockFile = Path.Combine(Path.GetDirectoryName(projectPath)!, "packages.lock.json");

        Assert.True(File.Exists(lockFile), $"{Path.GetFileName(projectPath)} has no packages.lock.json.");
    }

    [Fact]
    public void Global_json_pins_an_exact_dotnet_10_sdk_with_latest_patch()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoLayout.Root, "global.json")));
        JsonElement sdk = document.RootElement.GetProperty("sdk");

        string version = sdk.GetProperty("version").GetString()!;
        Assert.Matches(@"^10\.0\.\d{3}$", version);
        Assert.Equal("latestPatch", sdk.GetProperty("rollForward").GetString());
    }

    [Fact]
    public void Central_package_management_and_lock_files_are_enabled()
    {
        string packages = File.ReadAllText(Path.Combine(RepoLayout.Root, "Directory.Packages.props"));
        string build = File.ReadAllText(Path.Combine(RepoLayout.Root, "Directory.Build.props"));

        Assert.Contains("<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>", packages, StringComparison.Ordinal);
        Assert.Contains("<CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>", packages, StringComparison.Ordinal);
        Assert.Contains("<RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>", build, StringComparison.Ordinal);
        Assert.Contains("<Nullable>enable</Nullable>", build, StringComparison.Ordinal);
        Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", build, StringComparison.Ordinal);
        Assert.Contains("<NuGetAuditMode>all</NuGetAuditMode>", build, StringComparison.Ordinal);
    }

    [Fact]
    public void Nuget_config_clears_sources_and_maps_packages_to_nuget_org_only()
    {
        string config = File.ReadAllText(Path.Combine(RepoLayout.Root, "nuget.config"));

        Assert.Contains("<clear />", config, StringComparison.Ordinal);
        Assert.Contains("<packageSourceMapping>", config, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(config, "<add key="));
    }
}
