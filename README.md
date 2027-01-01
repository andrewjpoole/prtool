# prtool

A local CLI and viewer that make pull requests easier to understand and review. It turns a PR into a story: diff hunks grouped by intent and classed as trivial, supporting or significant. You read it in a browser on your own machine.

prtool has no LLM client and never holds a GitHub token. Your approved host agent (Claude Code or Copilot) writes the story and runs the validator. This is a PoC: outputs are review aids, not control evidence, and not regulatory guidance.

## Features

- **Fetch:** `prtool fetch owner/repo#n` snapshots a PR through `git` and the `gh` CLI.
- **Story grouping:** related hunks in an ordered narrative across files, each class-tagged. `prtool validate` and `prtool coverage` enforce a versioned schema and 100% hunk coverage.
- **Local viewer:** `prtool serve` on `127.0.0.1`, with a React app that has a story tree, diffs with syntax highlighting, and light and dark themes.
- **PR stats:** a collapsible table at the top of the story showing changed lines per class (significant, supporting, trivial), files changed and share of the PR for each directory, with a depth setting, so you can see the split between `src/`, `tests/`, `docs/` and so on at a glance.
- **Open in GitHub:** a button in the viewer header opens the PR on github.com in a new tab.
- **Remove finished PRs from the landing page:** a Remove button deletes a PR's snapshot, stories and review marks after you type its name to confirm.
- **Bookmarks:** bookmark a line or range of lines in any file, with a label and note, to come back to later. They are personal, kept by your local server, marked in the gutter, listed in the tree and on the stories page.
- **GitHub comments:** read, post, edit and delete inline comments, replies, conversation comments, pending reviews and reactions from the viewer, through your `gh` login. Posts go straight to GitHub when you submit; the server still binds each write to a single-use token. Comments are cached apart from the story and never reach the author agent.
- **Review marking:** mark hunks reviewed, or any range of lines in a file. Progress is saved locally and is never sent anywhere.
- **Rendered markdown:** `.md` files show rendered, side by side or inline, with the changed words, whitespace and table cells highlighted. A switch gets you back to raw. The content is sanitised and images are never loaded.
- **Rabbit holes:** agent-made trails through code, including files the PR did not change, with a way back up. `prtool rabbit-hole` and `prtool files` manage them.
- **Story editing:** `prtool story` edits and renders stories through the same validator, writing a new file each time.
- **Safety by default:** snapshots keep the eval-only data apart from what the author agent sees and `prtool purge` deletes the cache.

## Quick start

Needs the .NET SDK pinned in `global.json`, Node for the viewer, and an authenticated `gh`.

```bash
dotnet build
dotnet run --project src/PrTooling.Cli -- fetch owner/repo#123
dotnet run --project src/PrTooling.Cli -- serve
```

A story comes from running the author prompt in `prompts/retro-author.md` with your host agent. See `prompts/README.md`.

## Docs

- [Plan and experiments](docs/PLAN.md), [experiment log](docs/experiments/README.md)
- [Safety model](docs/safety.md)
- [Story schema](docs/schema/README.md)
- Design notes in [docs/design](docs/design)

## Status

Experiment 1 (story grouping) has passed. Next is Experiment 2, change classification. Call-graph navigation is planned (`prtool lsp doctor` and `prtool lsp prepare` exist; there is no viewer support yet; see `docs/design/lsp.md` and the LSP section of `docs/safety.md`), as are narrated debugger walkthroughs.
