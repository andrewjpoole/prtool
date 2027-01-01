# Safety

PoC guardrails. Short on purpose. Not regulatory guidance.

## Hygiene

- No raw fixtures or snapshots are committed. `fixtures/raw/` and `.prtool/` are gitignored, and CI fails if a tracked file under `fixtures/` is outside `fixtures/synthetic/`. Agents have deny rules on `fixtures/raw`, `.prtool` and `.env*`.
- gitleaks scans this repository's history in CI and in `eng/gitleaks.sh`. It does not scan snapshots; secrets in the benchmark repository are not prtool's concern.
- `prtool fetch` keeps the merge base and head commits in `.prtool/git/` (gitignored), including their author and committer emails. They are never copied into a snapshot. `prtool purge` deletes them.
- Never print or commit credentials. prtool holds none; `gh` keeps its own token.
- Benchmark specifics (repo, PR list) live only in the gitignored `docs/private/`. Tracked content stays generic: no org names, internal hosts, emails or PR numbers.
- Keep PII to the minimum needed, with a legitimate reason for any you hold.

## Review comments and the author

The retro-author is told not to read review comments, review threads or commits made after the PR was opened. This is not a security rule. Those are the ground truth we score against (Exp 2 and 3 especially), so seeing them would make the experiment dishonest.

Enforcement is off for the PoC: the session is a normal one with `gh` available. Record in each Exp 1 result that the agent had `gh` access, so the possible leak is known. Technical enforcement comes back only if we reach Exp 2 scoring. The story is written to the `stories/` folder (`prtool story path`).

## Context files

`prtool fetch`, `prtool files fetch` and the checks use `gh` read-only (GitHub comments are the one exception, next section). `prtool files fetch` may read a file from any repository the signed-in `gh` user can access, so a rabbit-hole trail can follow code into other repositories, with two `gh api` GET shapes (`GhContextRead`: a file at a pinned commit, and a repository's default-branch head). The limits: validated paths, 1 MB per file, text only, 200 files and 20 MB per snapshot, cached locally with a SHA-256 index. Fetched code is private source that may reach the model through the author agent, like the PR's own code. `prtool serve` calls `gh` only for GitHub comments (next section).

## GitHub comments (the only gh writes)

`prtool serve` can read, post, edit and delete GitHub comments through `gh` (`docs/design/github-comments.md`). Everything is signed in as your `gh` user; prtool never reads or prints a token and the browser never holds one.

- **Closed set of gh calls.** `GhArgumentPolicy` allows input-taking calls only in `GhWriteShapes`: `gh api graphql --input -` with a query that equals one of 12 registered constants (one read, eleven mutations: resolve/unresolve a thread, add/edit/delete a conversation comment, edit/delete a review comment, add/remove a reaction, create a pending review, add a thread to it, submit it) and two REST POSTs (`repos/<o>/<r>/pulls/<n>/comments`, and `.../comments/<id>/replies`). There is no merge, close, label, review dismissal, deletion of anyone else's comment, or repository or branch change. Owner, repository and numbers are validated before an endpoint is built; node ids must match `[A-Za-z0-9_=-]{4,200}`.
- **Text never on a command line.** Bodies and every variable travel as JSON on stdin; the policy parses that JSON, requires exactly the operation's variables, and checks each one (body up to 65536 characters, no control characters, path without `..`, enum values).
- **Two requests per write, no confirmation dialog.** The viewer posts straight away when you submit (the user chose to drop the dialog); the server still takes two requests. The preview returns repo, PR number, your login and the body; the write must carry a single-use nonce (2 minutes) bound to the repository, PR and the whole operation, body included. A nonce is spent by the first attempt, right or wrong. Same-origin, content-type, cookie and size guards apply as for every other POST.
- **Only your own comments, only this PR.** Before a preview and again before the write, the PR's comments are fetched from GitHub; every id must be in that fresh data, and edit or delete needs the comment to be yours (author equals your login and GitHub says you can update or delete it). A changed `gh` login between preview and confirm refuses the write.
- **Honest failures.** A write is never retried. It counts as done only when GitHub confirms it; GitHub errors reach the viewer through the stderr redactor.
- **Kept apart from the author.** Comments live only in `reviews/<o>/<r>/<n>/comments.cache.json` (0600, atomic, removed with the PR, a damaged file moved aside). They are never written into a snapshot, a story or anything an author agent reads, so the retro-author honesty rule holds.

The model never sees comment text through prtool, and none of this is regulatory guidance.

## Code navigation (LSP)

`prtool lsp prepare` (and, in later slices, the viewer) can check out one PR's head and run a language server and build tooling on it (`docs/design/lsp.md`). Off by default; nothing here runs without you accepting this warning: "Code navigation runs build tooling from this PR on your machine. The PR's code can run commands, read files your user can read and use your network. Only enable it for PRs you trust." The code path needs a `WorktreeConsent`; the CLI gives one only for `--accept-risk`.

- **What runs.** `dotnet restore` or `npm ci --ignore-scripts` inside the checkout, then the language server (csharp-ls 0.28.0, typescript-language-server 5.1.3, optionally Roslyn LS). MSBuild, NuGet and analyzers load code and targets from the PR, so restore and server start execute the PR's code. Source generators and analyzers run when the server loads the solution.
- **Scrubbed.** Children start from an empty environment: a minimal PATH, and HOME, TMPDIR and XDG directories that are new and empty under `.prtool/work/.../session`, NuGet and npm caches inside it, telemetry off. No `GH_*`, `GITHUB_*`, `AZURE_*`, `AWS_*`, token, key, password or SSH-agent variable is passed or accepted. Your git configuration is not read by the checkout.
- **Not protected.** There is no sandbox. The PR's code runs as you, so a hostile PR can still read anything your account can read (files, keychain items reachable without a prompt, cloud credentials in your home directory) and use the network, and restore needs the network. The scrub and the throwaway directory reduce accidents and casual attacks, not a determined one. For PRs from outside your trust boundary use a container or VM, or do not enable it.
- **Pinned servers.** Each server is launched by an explicit absolute path (never PATH lookup) after its files match the SHA-256 in `PrTooling.Lsp`; a mismatch refuses to start. `prtool lsp doctor` checks this and prints install commands as text. prtool never downloads or installs a server.
- **Network.** Only three things use it: the existing `gh`/git reads, the depth-1 `git fetch` of the head's file contents (one PR, on request), and the restore step. The language client has no network types.
- **Git shapes.** Two new exact git argument lists, for a worktree session only: `fetch --depth=1 <https://github.com/o/r.git> <headSha>` (the head is the session's own; no other URL, ref or option), and `checkout --detach --force --quiet <headSha>` with the fixed `--work-tree`, `core.bare=false`, `core.symlinks=false`, `core.fsmonitor=false`, `core.autocrlf=false`, `core.protectNTFS=true` options. Everything else (other paths, branches, submodules, worktree add, reset, config) is refused, and tests cover each bypass.
- **Where and cleanup.** `.prtool/work/<o>/<r>/<n>/<headSha>/` with 0700 directories, gitignored and unreadable to the author agents by the existing deny rules. Removing a PR in the viewer deletes it with no-follow handles (a link inside is removed as a link); `prtool purge` deletes all of `.prtool`.
- **Output is untrusted text.** Server results are bounded (message size, 500 results) and never sent to a model by prtool. Stderr kept for diagnostics is cut and stripped of control characters.

Not regulatory guidance; these are engineering controls for a review tool.

## Redaction

Dropped for the PoC, and the library is removed. If needed later it would be rebuilt as a filter inside `prtool fetch`. The earlier threat model, ADRs and redaction spec are in git history, for example `git log --diff-filter=D -- docs/security/threat-model.md`.
