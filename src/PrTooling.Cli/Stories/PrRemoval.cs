using PrTooling.Store;

namespace PrTooling.Cli.Stories;

/// <summary>
/// Deletes everything the viewer holds for one PR: the snapshot (<c>fixtures/raw/o/r/n</c>, with its context partition and the lock file
/// beside it), the stories (<c>stories/o/r/n</c>), the review progress (<c>reviews/o/r/n</c>) and, when a work root is given, the code-navigation worktree (<c>.prtool/work/o/r/n</c>). The owner, repo and number are validated by
/// the caller's route patterns; the roots are the server's own.
/// <para>
/// A root must be spelled as its own canonical path (a link at the root or at any parent refuses). Each target is then reached by directory
/// handles opened with no-follow, one component at a time (<see cref="NoFollowTree"/>), and every deletion is relative to those handles. The
/// guarantee: a link swapped in at any time is either refused or removed as a link, never followed, so nothing outside the three roots is
/// ever deleted. All three chains are opened (and refused) before anything is deleted. The caller holds the review store's lock; the
/// context lock is taken here. Never reports a path.
/// </para>
/// </summary>
internal static class PrRemoval
{
    internal enum Outcome
    {
        Removed,
        NothingThere,
        Refused,
        Failed,
    }

    internal sealed record Result(Outcome Outcome, bool Snapshot = false, int Stories = 0, bool Reviews = false);

    /// <summary>The handles down to <c>root/o/r/n</c>; <see cref="Number"/> is -1 when the target does not exist.</summary>
    private sealed class Chain(string root, string owner, string repo, string number) : IDisposable
    {
        public string Root { get; } = root;

        public string Owner { get; } = owner;

        public string Repo { get; } = repo;

        public string NumberName { get; } = number;

        public int RootFd { get; private set; } = -1;

        public int OwnerFd { get; private set; } = -1;

        public int RepoFd { get; private set; } = -1;

        public int Number { get; private set; } = -1;

        public bool Exists => Number >= 0;

        private bool _missing;

        /// <summary>False when anything is a link, a file where a directory belongs, or otherwise not as expected.</summary>
        public bool TryOpen()
        {
            string trimmed = Root.Length > 1 ? Root.TrimEnd('/') : Root;
            if (!NoFollowTree.Supported || !Path.IsPathFullyQualified(trimmed))
            {
                return false;
            }

            if (!Directory.Exists(trimmed) && !File.Exists(trimmed) && new FileInfo(trimmed).LinkTarget is null)
            {
                // The root itself does not exist (no review mark was ever saved): nothing to remove there.
                return true;
            }

            if (!string.Equals(PurgeCommand.RealPath(trimmed), trimmed, StringComparison.Ordinal))
            {
                return false;
            }

            NoFollowTree.Opened root = NoFollowTree.OpenRoot(trimmed);
            if (!root.Ok)
            {
                return root.Missing;
            }

            RootFd = root.Fd;
            if (!Step(RootFd, Owner, fd => OwnerFd = fd) || !Step(OwnerFd, Repo, fd => RepoFd = fd) || !Step(RepoFd, NumberName, fd => Number = fd))
            {
                // Missing: nothing is there, which is fine. Anything else is a link or a file in the way.
                return _missing;
            }

            // Belt and braces (the deletion itself never re-resolves a path): the target must be spelled as it is on disk, so a
            // differently cased request on a case-insensitive file system does not delete another spelling's PR.
            string spelled = Path.Combine(trimmed, Owner, Repo, NumberName);
            return string.Equals(PurgeCommand.RealPath(spelled), spelled, StringComparison.Ordinal);
        }

        public void Dispose()
        {
            NoFollowTree.Close(Number);
            NoFollowTree.Close(RepoFd);
            NoFollowTree.Close(OwnerFd);
            NoFollowTree.Close(RootFd);
        }

        private bool Step(int parent, string name, Action<int> assign)
        {
            NoFollowTree.Opened child = NoFollowTree.OpenChild(parent, name);
            if (child.Ok)
            {
                assign(child.Fd);
                return true;
            }

            _missing = child.Missing;
            return false;
        }
    }

    public static Result Run(string rawRoot, string storiesRoot, string reviewsRoot, string owner, string repo, string number, string? workRoot = null)
    {
        using var snapshot = new Chain(rawRoot, owner, repo, number);
        using var stories = new Chain(storiesRoot, owner, repo, number);
        using var reviews = new Chain(reviewsRoot, owner, repo, number);
        using var work = workRoot is null ? null : new Chain(workRoot, owner, repo, number);
        if (!snapshot.TryOpen() || !stories.TryOpen() || !reviews.TryOpen() || (work is not null && !work.TryOpen()))
        {
            return new Result(Outcome.Refused);
        }

        if (!snapshot.Exists && !stories.Exists && !reviews.Exists && work?.Exists != true)
        {
            return new Result(Outcome.NothingThere);
        }

        try
        {
            int storyFiles = 0;
            if (snapshot.Exists && !DeleteSnapshot(snapshot))
            {
                return new Result(Outcome.Failed);
            }

            if (stories.Exists)
            {
                storyFiles = Delete(stories, countSuffix: ".json");
                if (storyFiles < 0)
                {
                    return new Result(Outcome.Failed);
                }
            }

            if (reviews.Exists && Delete(reviews, countSuffix: string.Empty) < 0)
            {
                return new Result(Outcome.Failed);
            }

            // The code-navigation worktree (.prtool/work/o/r/n, docs/design/lsp.md): the caller has stopped any language server first.
            if (work?.Exists == true && Delete(work, countSuffix: string.Empty) < 0)
            {
                return new Result(Outcome.Failed);
            }

            return new Result(Outcome.Removed, snapshot.Exists, storyFiles, reviews.Exists);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SnapshotException or ArgumentException)
        {
            return new Result(Outcome.Failed);
        }
    }

    /// <summary>Empties and removes the target directory, then the emptied repo and owner directories. The root is never removed.</summary>
    private static int Delete(Chain chain, string countSuffix)
    {
        int counted = NoFollowTree.DeleteContents(chain.Number, countSuffix);
        if (counted < 0 || !NoFollowTree.RemoveEmptyDirectory(chain.RepoFd, chain.NumberName))
        {
            return -1;
        }

        // Pruning is best effort: a directory that is not empty stays.
        _ = NoFollowTree.RemoveEmptyDirectory(chain.OwnerFd, chain.Repo);
        _ = NoFollowTree.RemoveEmptyDirectory(chain.RootFd, chain.Owner);
        return counted;
    }

    private static bool DeleteSnapshot(Chain chain)
    {
        string lockFile = "." + chain.NumberName + ".context.lock";
        bool deleted = false;
        void Remove() => deleted = Delete(chain, string.Empty) >= 0;

        ContextFiles? context = null;
        try
        {
            context = ContextFiles.Open(Path.Combine(chain.Root, chain.Owner, chain.Repo, chain.NumberName));
        }
        catch (SnapshotException)
        {
            // Not a readable snapshot (a damaged one): there is no writer to wait for.
        }

        if (context is null)
        {
            Remove();
        }
        else
        {
            context.RunExclusive(Remove, removeLockFile: false);
        }

        if (deleted)
        {
            // The lock file sits beside the snapshot in the repo directory; the repo directory may already be pruned.
            _ = NoFollowTree.RemoveFile(chain.RepoFd, lockFile);
            _ = NoFollowTree.RemoveEmptyDirectory(chain.OwnerFd, chain.Repo);
            _ = NoFollowTree.RemoveEmptyDirectory(chain.RootFd, chain.Owner);
        }

        return deleted;
    }
}
