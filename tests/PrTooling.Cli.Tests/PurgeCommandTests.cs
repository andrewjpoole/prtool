using PrTooling.Cli.Tests.Configuration;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool purge</c> (M0-plan WI-06 "Also"; threat model §1.1 item 7): deletes fixtures/raw/ and
/// .prtool/ under the solution root only after the exact confirmation word. All in a temporary tree.
/// </summary>
public sealed class PurgeCommandTests
{
    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(ConfigTestTree tree, string input, string? currentDirectory = null)
    {
        CliHost host = tree.Host(new FakeProcessRunner(), currentDirectory) with { Input = new StringReader(input) };
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(["purge"], stdout, stderr, _ => null, host);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>The real path purge prints and deletes (temp directories can sit behind a link, e.g. /var on macOS).</summary>
    private static string Real(ConfigTestTree tree, string target) => PurgeCommand.RealPath(tree.SolutionRoot) + "/" + target;

    private static (string Raw, string Prtool) Populate(ConfigTestTree tree)
    {
        string raw = Path.Combine(tree.SolutionRoot, "fixtures", "raw");
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(raw, "example-org", "example-repo", "42", "manifest.json"), "{}");
        tree.WriteFile(Path.Combine(prtool, "git", "example-org", "example-repo", "HEAD"), "x");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "not a real key");
        return (raw, prtool);
    }

    [Fact]
    public async Task The_confirmation_word_deletes_fixtures_raw_and_prtool_including_git_and_the_key()
    {
        using var tree = new ConfigTestTree();
        (string raw, string prtool) = Populate(tree);
        string synthetic = tree.WriteFile(Path.Combine(tree.SolutionRoot, "fixtures", "synthetic", "keep.txt"), "keep");

        (int exitCode, string output, _) = await RunAsync(tree, "purge\n");

        Assert.Equal(0, exitCode);
        Assert.False(Directory.Exists(raw));
        Assert.False(Directory.Exists(prtool));
        Assert.True(File.Exists(synthetic), "only fixtures/raw is deleted, not fixtures/");
        Assert.Contains("Deleted " + Real(tree, "fixtures/raw") + "\n", output.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("Deleted " + Real(tree, ".prtool") + "\n", output.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("y\n")]
    [InlineData("yes\n")]
    [InlineData("PURGE\n")]
    [InlineData("purge it\n")]
    [InlineData(" purge\n")]
    [InlineData("purge \n")]
    [InlineData("\tpurge\n")]
    [InlineData("purge\t\n")]
    public async Task Anything_but_the_confirmation_word_deletes_nothing(string input)
    {
        using var tree = new ConfigTestTree();
        (string raw, string prtool) = Populate(tree);

        (int exitCode, string output, _) = await RunAsync(tree, input);

        Assert.Equal(PurgeCommand.NotConfirmedExitCode, exitCode);
        Assert.True(Directory.Exists(raw));
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains("Nothing was deleted", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_existing_targets_are_listed_and_deleted()
    {
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");

        (int exitCode, string output, _) = await RunAsync(tree, "purge\n");

        Assert.Equal(0, exitCode);
        Assert.False(Directory.Exists(prtool));
        Assert.DoesNotContain(Path.Combine("fixtures", "raw"), output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_to_purge_needs_no_confirmation()
    {
        using var tree = new ConfigTestTree();
        (int exitCode, string output, _) = await RunAsync(tree, string.Empty);
        Assert.Equal(0, exitCode);
        Assert.Contains("Nothing to purge", output, StringComparison.Ordinal);
    }

    private static void AssertRefusedBeforeAsking(int exitCode, string output)
    {
        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.DoesNotContain("Type '", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Deleted", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_linked_fixtures_parent_is_refused_and_nothing_is_deleted()
    {
        // Faramir WI-06 B2: fixtures/ (tracked, so a commit can make it a link) points elsewhere;
        // purge must not delete elsewhere/raw, and prints where the spelled path really goes.
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, "elsewhere"));
        string precious = tree.WriteFile(Path.Combine(elsewhere, "raw", "precious.txt"), "keep");
        Directory.CreateSymbolicLink(Path.Combine(tree.SolutionRoot, "fixtures"), elsewhere);

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(precious));
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains(PurgeCommand.RealPath(Path.Combine(elsewhere, "raw"))!, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fixtures_raw_target_that_is_a_link_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, "elsewhere"));
        string precious = tree.WriteFile(Path.Combine(elsewhere, "precious.txt"), "keep");
        ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.SolutionRoot, "fixtures"));
        Directory.CreateSymbolicLink(Path.Combine(tree.SolutionRoot, "fixtures", "raw"), elsewhere);

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(precious));
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains(PurgeCommand.RealPath(elsewhere)!, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dangling_link_at_a_target_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");
        ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.SolutionRoot, "fixtures"));
        Directory.CreateSymbolicLink(Path.Combine(tree.SolutionRoot, "fixtures", "raw"), Path.Combine(tree.Root, "missing"));

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains("cannot be read", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fixtures_raw_target_that_is_a_file_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");
        string raw = tree.WriteFile(Path.Combine(tree.SolutionRoot, "fixtures", "raw"), "a file");

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(raw));
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains("is a file", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_prtool_target_that_is_a_file_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        string raw = Path.Combine(tree.SolutionRoot, "fixtures", "raw");
        string snapshot = tree.WriteFile(Path.Combine(raw, "example-org", "example-repo", "42", "manifest.json"), "{}");
        string prtool = tree.WriteFile(Path.Combine(tree.SolutionRoot, ".prtool"), "a file");

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(snapshot));
        Assert.True(File.Exists(prtool));
        Assert.Contains("is a file", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_root_reached_through_a_link_purges_the_real_targets_and_prints_real_paths()
    {
        // The parent of .prtool is the root itself: a root reached through a link is legitimate, and
        // the targets are checked against (and deleted at) the root's real path.
        using var tree = new ConfigTestTree();
        (string raw, string prtool) = Populate(tree);
        string linkedSolution = Path.Combine(tree.Root, "linked-solution");
        Directory.CreateSymbolicLink(linkedSolution, tree.SolutionRoot);
        string linkedStart = Path.Combine(linkedSolution, Path.GetRelativePath(tree.SolutionRoot, tree.StartDirectory));
        CliHost host = new CliHost(linkedStart, () => tree.Root, new FakeProcessRunner()) with { Input = new StringReader("purge\n") };
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        string realPrtool = Real(tree, ".prtool");

        int exitCode = await CliApp.RunAsync(["purge"], stdout, stderr, _ => null, host);

        Assert.Equal(0, exitCode);
        Assert.False(Directory.Exists(raw));
        Assert.False(Directory.Exists(prtool));
        Assert.Contains("Deleted " + realPrtool, stdout.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(linkedSolution, stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_target_that_is_a_link_is_refused_and_nothing_is_deleted()
    {
        using var tree = new ConfigTestTree();
        (string raw, _) = Populate(tree);
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, "elsewhere"));
        File.WriteAllText(Path.Combine(elsewhere, "precious.txt"), "keep");
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        Directory.Delete(prtool, recursive: true);
        Directory.CreateSymbolicLink(prtool, elsewhere);

        (int exitCode, _, string error) = await RunAsync(tree, "purge\n");

        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.Contains("symbolic link", error, StringComparison.Ordinal);
        Assert.Contains(PurgeCommand.RealPath(elsewhere)!, error, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(elsewhere, "precious.txt")));
        Assert.True(Directory.Exists(raw), "nothing is deleted when any target is refused");
    }

    [Fact]
    public async Task A_link_inside_a_target_is_removed_without_following_it()
    {
        using var tree = new ConfigTestTree();
        (string raw, _) = Populate(tree);
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, "elsewhere"));
        File.WriteAllText(Path.Combine(elsewhere, "precious.txt"), "keep");
        Directory.CreateSymbolicLink(Path.Combine(raw, "link-out"), elsewhere);

        (int exitCode, _, _) = await RunAsync(tree, "purge\n");

        Assert.Equal(0, exitCode);
        Assert.False(Directory.Exists(raw));
        Assert.True(File.Exists(Path.Combine(elsewhere, "precious.txt")));
    }

    [Fact]
    public async Task The_root_comes_from_the_binary_location_not_the_current_directory()
    {
        using var tree = new ConfigTestTree();
        Populate(tree);
        string checkout = tree.CreatePlantedCheckout();
        string plantedRaw = ConfigTestTree.CreatePrivateDirectory(Path.Combine(checkout, "fixtures", "raw"));

        (int exitCode, string output, _) = await RunAsync(tree, "purge\n", currentDirectory: checkout);

        Assert.Equal(0, exitCode);
        Assert.True(Directory.Exists(plantedRaw));
        Assert.DoesNotContain(checkout, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_solution_root_purge_refuses()
    {
        using var tree = new ConfigTestTree(withSolution: false);
        (int exitCode, _, string error) = await RunAsync(tree, "purge\n");
        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.Contains("nothing to purge", error, StringComparison.Ordinal);
    }

    // ---- Faramir WI-06 B2-r: the targets are checked again after the confirmation, immediately
    // before each delete. Each swap below happens inside ReadLine, i.e. while the prompt waits.

    /// <summary>Runs <paramref name="duringPrompt"/> when purge reads the answer, then answers "purge".</summary>
    private sealed class SwapWhileWaitingReader(Action duringPrompt) : TextReader
    {
        public bool Asked { get; private set; }

        public override string? ReadLine()
        {
            Asked = true;
            duringPrompt();
            return PurgeCommand.ConfirmationWord;
        }
    }

    private static async Task<(int ExitCode, string Output, string Error, bool Asked)> RunSwappingAsync(CliHost host, Action duringPrompt)
    {
        var reader = new SwapWhileWaitingReader(duringPrompt);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(["purge"], stdout, stderr, _ => null, host with { Input = reader });
        return (exitCode, stdout.ToString(), stderr.ToString(), reader.Asked);
    }

    /// <summary>A directory outside the solution root holding a file that must survive.</summary>
    private static (string Directory, string Sentinel) Victim(ConfigTestTree tree, string relative)
    {
        string directory = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, relative));
        return (directory, tree.WriteFile(Path.Combine(directory, "precious.txt"), "keep"));
    }

    [Fact]
    public async Task A_fixtures_parent_swapped_for_a_link_while_waiting_deletes_nothing_outside_the_root()
    {
        // Faramir Q04: fixtures/ becomes a link to victim/ (victim/raw exists) after the check.
        using var tree = new ConfigTestTree();
        (_, string prtool) = Populate(tree);
        string victim = ConfigTestTree.CreatePrivateDirectory(Path.Combine(tree.Root, "victim"));
        string precious = tree.WriteFile(Path.Combine(victim, "raw", "precious.txt"), "keep");
        string fixtures = Path.Combine(tree.SolutionRoot, "fixtures");
        string aside = Path.Combine(tree.Root, "fixtures-aside");

        (int exitCode, string output, string error, bool asked) = await RunSwappingAsync(tree.Host(new FakeProcessRunner()), () =>
        {
            Directory.Move(fixtures, aside);
            Directory.CreateSymbolicLink(fixtures, victim);
        });

        Assert.True(asked);
        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.True(File.Exists(precious), "victim/raw outside the root must survive");
        Assert.True(Directory.Exists(Path.Combine(aside, "raw")), "the moved fixtures/raw is not deleted either");
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")), "nothing further is deleted after a refusal");
        Assert.DoesNotContain("Deleted", output, StringComparison.Ordinal);
        Assert.Contains(PurgeCommand.RealPath(Path.Combine(victim, "raw"))!, error, StringComparison.Ordinal);
        Assert.Contains("changed while waiting", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_prtool_target_swapped_for_a_link_while_waiting_is_refused_and_the_link_target_survives()
    {
        using var tree = new ConfigTestTree();
        (string raw, string prtool) = Populate(tree);
        (string victim, string precious) = Victim(tree, "victim");
        string aside = Path.Combine(tree.Root, "prtool-aside");

        (int exitCode, string output, string error, bool asked) = await RunSwappingAsync(tree.Host(new FakeProcessRunner()), () =>
        {
            Directory.Move(prtool, aside);
            Directory.CreateSymbolicLink(prtool, victim);
        });

        Assert.True(asked);
        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.True(File.Exists(precious), "the link target outside the root must survive");
        Assert.True(File.Exists(Path.Combine(aside, "redaction.key")));
        Assert.False(Directory.Exists(raw), "fixtures/raw was unchanged and is deleted before .prtool is re-checked");
        Assert.Contains("Deleted " + Real(tree, "fixtures/raw"), output, StringComparison.Ordinal);
        Assert.DoesNotContain("Deleted " + Real(tree, ".prtool"), output, StringComparison.Ordinal);
        Assert.Contains(PurgeCommand.RealPath(victim)!, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_prtool_target_swapped_for_a_file_while_waiting_is_refused_and_the_file_survives()
    {
        using var tree = new ConfigTestTree();
        (_, string prtool) = Populate(tree);
        string aside = Path.Combine(tree.Root, "prtool-aside");

        (int exitCode, _, string error, _) = await RunSwappingAsync(tree.Host(new FakeProcessRunner()), () =>
        {
            Directory.Move(prtool, aside);
            File.WriteAllText(prtool, "a file");
        });

        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.True(File.Exists(prtool));
        Assert.Contains(Real(tree, ".prtool") + " is no longer a directory", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sibling-root")]
    [InlineData("case-variant")]
    public async Task A_root_link_retargeted_while_waiting_is_refused_and_nothing_is_deleted(string kind)
    {
        // The root is reached through a link (legitimate before the prompt); the link is pointed at a
        // decoy solution while the prompt waits. Neither tree loses anything. The decoy's real path is
        // one a prefix compare (<root>-decoy) or a case-insensitive compare (<parent>/SOLUTION) of
        // the root would accept.
        using var tree = new ConfigTestTree();
        if (kind == "case-variant" && !CaseSensitive(tree))
        {
            Assert.Skip("A case variant of the root is the same directory on a case-insensitive volume.");
        }

        (string raw, string prtool) = Populate(tree);
        string decoy = ConfigTestTree.CreatePrivateDirectory(kind == "case-variant"
            ? Path.Combine(tree.Root, tree.SolutionRoot[(tree.Root.Length + 1)..].ToUpperInvariant())
            : tree.SolutionRoot + "-decoy");
        string decoyRaw = tree.WriteFile(Path.Combine(decoy, "fixtures", "raw", "precious.txt"), "keep");
        string decoyKey = tree.WriteFile(Path.Combine(decoy, ".prtool", "precious.txt"), "keep");
        string linkedSolution = Path.Combine(tree.Root, "linked-solution");
        Directory.CreateSymbolicLink(linkedSolution, tree.SolutionRoot);
        string linkedStart = Path.Combine(linkedSolution, Path.GetRelativePath(tree.SolutionRoot, tree.StartDirectory));
        var host = new CliHost(linkedStart, () => tree.Root, new FakeProcessRunner());

        (int exitCode, string output, string error, bool asked) = await RunSwappingAsync(host, () =>
        {
            Directory.Delete(linkedSolution);
            Directory.CreateSymbolicLink(linkedSolution, decoy);
        });

        Assert.True(asked);
        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.True(File.Exists(decoyRaw));
        Assert.True(File.Exists(decoyKey));
        Assert.True(Directory.Exists(raw));
        Assert.True(Directory.Exists(prtool));
        Assert.DoesNotContain("Deleted", output, StringComparison.Ordinal);
        Assert.Contains(PurgeCommand.RealPath(decoy)!, error, StringComparison.Ordinal);
    }

    // ---- Elrond WI-06 N1/N2: link destinations that a prefix or case-insensitive compare would
    // accept. Each is refused before the prompt and, separately, when swapped in while waiting.

    public static TheoryData<string> NearMissDestinations() => ["inside-root", "sibling-root", "case-variant"];

    private static bool CaseSensitive(ConfigTestTree tree)
    {
        tree.WriteFile(Path.Combine(tree.Root, "case-probe"), "x");
        return !File.Exists(Path.Combine(tree.Root, "CASE-PROBE"));
    }

    /// <summary>
    /// Makes the spelled fixtures/raw resolve to a near-miss directory holding a sentinel, and returns
    /// the sentinel and the directory's real path. fixtures/ must not exist yet. The link is at the
    /// fixtures/ parent, so the final component stays a real directory and only the real-path compare
    /// (not the lstat check) can refuse it.
    /// </summary>
    private static (string Sentinel, string RealDestination) MakeNearMiss(ConfigTestTree tree, string kind)
    {
        string root = tree.SolutionRoot;
        string fixtures = Path.Combine(root, "fixtures");
        Assert.False(Path.Exists(fixtures));
        string? linkedParent = kind switch
        {
            "inside-root" => Path.Combine(root, "src", "keep-me"),
            "sibling-root" => root + "-evil/fixtures", // its real path starts with the root's text
            "case-variant" when CaseSensitive(tree) => Path.Combine(root, "FIXTURES"), // Linux
            "case-variant" => null,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
        string destination;
        if (linkedParent is null)
        {
            // Case-insensitive volume (macOS default): the on-disk spelling is Fixtures/RAW, so the
            // spelled fixtures/raw opens it and realpath returns the other case.
            destination = ConfigTestTree.CreatePrivateDirectory(Path.Combine(root, "Fixtures", "RAW"));
        }
        else
        {
            destination = ConfigTestTree.CreatePrivateDirectory(Path.Combine(linkedParent, "raw"));
            Directory.CreateSymbolicLink(fixtures, linkedParent);
        }

        string sentinel = tree.WriteFile(Path.Combine(destination, "precious.txt"), "keep");
        string realDestination = PurgeCommand.RealPath(destination)!;
        Assert.NotEqual(Real(tree, "fixtures/raw"), realDestination);
        // The near-miss property each row relies on: a prefix compare or a case-insensitive compare
        // would accept the destination.
        if (kind == "case-variant")
        {
            Assert.Equal(Real(tree, "fixtures/raw"), realDestination, ignoreCase: true);
        }
        else
        {
            Assert.StartsWith(PurgeCommand.RealPath(tree.SolutionRoot)!, realDestination, StringComparison.Ordinal);
        }
        return (sentinel, realDestination);
    }

    [Theory]
    [MemberData(nameof(NearMissDestinations))]
    public async Task A_fixtures_raw_that_resolves_to_a_near_miss_is_refused_before_asking(string kind)
    {
        using var tree = new ConfigTestTree();
        string prtool = Path.Combine(tree.SolutionRoot, ".prtool");
        tree.WriteFile(Path.Combine(prtool, "redaction.key"), "x");
        (string sentinel, string realDestination) = MakeNearMiss(tree, kind);

        (int exitCode, string output, string error) = await RunAsync(tree, "purge\n");

        AssertRefusedBeforeAsking(exitCode, output);
        Assert.True(File.Exists(sentinel));
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")));
        Assert.Contains(realDestination, error, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(NearMissDestinations))]
    public async Task A_fixtures_raw_swapped_for_a_near_miss_while_waiting_is_refused(string kind)
    {
        using var tree = new ConfigTestTree();
        (_, string prtool) = Populate(tree);
        string aside = Path.Combine(tree.Root, "fixtures-aside");
        string sentinel = string.Empty;
        string realDestination = string.Empty;

        (int exitCode, string output, string error, bool asked) = await RunSwappingAsync(tree.Host(new FakeProcessRunner()), () =>
        {
            Directory.Move(Path.Combine(tree.SolutionRoot, "fixtures"), aside);
            (sentinel, realDestination) = MakeNearMiss(tree, kind);
        });

        Assert.True(asked);
        Assert.Equal(PurgeCommand.RefusedExitCode, exitCode);
        Assert.True(File.Exists(sentinel), $"{kind}: the near-miss directory must survive");
        Assert.True(Directory.Exists(Path.Combine(aside, "raw")), "the moved fixtures/raw is not deleted either");
        Assert.True(File.Exists(Path.Combine(prtool, "redaction.key")), "nothing further is deleted after a refusal");
        Assert.DoesNotContain("Deleted", output, StringComparison.Ordinal);
        Assert.Contains(realDestination, error, StringComparison.Ordinal);
    }
}
