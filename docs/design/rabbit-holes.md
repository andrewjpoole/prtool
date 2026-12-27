# Rabbit holes

Status: draft for review. Nothing built yet. This is Exp 4 ("linkable comments and tours") in its product form.

A **rabbit hole** is a trail through code that starts at a place in the review, dives as deep as it needs to (follow a flow through several methods), and always shows the way back up to where it started. A reviewer can walk one an agent prepared, or start one on the fly wherever the code calls into or refers to something else.

## Decisions already made

- Name: **rabbit holes** (UI, docs and CLI: `prtool rabbit-hole ...`).
- Stops may be in files the PR did **not** change, opened on demand (see "Unchanged files"; this is the part that needs a security review).
- Main trails are written by an agent through the CLI, stored in the story, and shown under the story in the tree (Story mode). Temporary trails are made by any user in the viewer and stay local until promoted.
- Navigation uses ordinary URLs and browser history: Back works, links are shareable.
- No new libraries.

## Model (schema 1.2, additive)

A new optional top-level array `rabbitHoles`. It is separate from `tours`: tours stay a linear narrative; a rabbit hole has depth, an origin and may leave the diff.

```
rabbitHole { id, title, summary?, order, groupId?, origin: anchor, stops: [stop] }
stop       { id, anchor, depth: 0.., note? (markdown, <= 4000), links? }
```

- `groupId` places the hole under that story group in the tree; without it, it sits under a "Rabbit holes" node.
- `origin` is where the reader started (a changed line range, usually inside a change). "Back to the start" always goes there.
- `depth` is the stack: the first stop is depth 0; each next stop's depth is at most the previous plus 1 (go one level deeper at a time) and may drop any number of levels (pop back up). "Up" means the previous stop with a smaller depth.
- Anchors keep their shape (path, side, lines). A stop's anchor may name a file outside the diff (head side, lines required). The validator checks shape always, and checks line bounds whenever it has the file (a touched file, or a fetched context file). Rules: INV-RH-1 id uniqueness, INV-RH-2 depth rule, INV-RH-3 `groupId` resolves, INV-RH-4 origin resolves like a comment anchor, INV-RH-5 stop anchors satisfy INV-ANC-1 and, for files in the diff, INV-ANC-2.
- Reader rule INV-VER-1 moves to 1.2; writers that use rabbit holes set `schemaVersion` to `1.2`.
- Later: a `rabbit://<hole>/<stop>` link scheme so comments can link into a trail.

## Navigation and URLs

- Story: `/s/<o>/<r>/<n>/<story>.json`. Code view: `/f/<o>/<r>/<n>/<story>.json?path=...&side=head&lines=10-24`. Trail: `.../h/<hole>/<stop>` for a stored hole; an ad-hoc trail carries its stops in a `trail=` query parameter (`path:lines;depth,...`), so a copied URL reproduces it.
- Each dive is a `pushState`, so the browser Back button climbs one step. A breadcrumb bar shows the stack (origin > stop > stop). Clicking a crumb, "Up" or "Back to start" goes to that place, using history steps when the target is behind the current position and a new entry otherwise.
- Opening someone else's URL needs the same story file and snapshot on your machine; the app says so if it cannot resolve the path.

## Making a trail on the fly

In any code view, select lines, press "Dive", and pick a file (a path box with suggestions from the files the app knows). This creates a temporary trail with the selection as origin. Following a symbol automatically needs a language service, which is Exp 5 and out of scope here. Temporary trails live in the URL and in a local file (`reviews/<o>/<r>/<n>/trails.json`); `prtool rabbit-hole import` adds one to a story as a new story version.

## Review marks

Each stop can be marked **Seen**, stored locally with the other review progress (never code, only ids). A stop whose range overlaps diff hunks also offers "Mark overlapping hunks reviewed". Line-level review tracking is Exp 3; until then marks are per stop and per unit.

## CLI and agent

- `prtool rabbit-hole add --story <f> --snapshot <dir> --spec <ops.json>` and `remove`: write a new story version, validated, never in place (the `story edit` pattern, same Execute path).
- `prompts/rabbit-hole-author.md`: an agent traces a flow from a changed method, names the stops, writes short notes per stop, and runs the CLI. It reads the diff, the snapshot files and (phase 2) fetched context files.

## Unchanged files (phase 2: the security-sensitive part)

The snapshot holds only changed files, and fetch is deliberately blobless with lazy fetch disabled, so unchanged files are not on disk. Git cannot supply them without breaking that design. Proposal:

1. A read-only GitHub contents read: `gh api repos/<owner>/<repo>/contents/<path>?ref=<headSha>` with the raw media type. One narrow addition to the gh allowlist: GET only, the PR's own allowlisted repository only, `ref` fixed to the story's `headSha`, path validated (no `..`, no leading `/`, no control characters, 1 to 400 characters), a size cap (1 MB), text only. Symlinks, submodules and directories are refused.
2. Results are cached under `author-visible/context/head/<path>` and listed in the manifest with a SHA-256, so each file is fetched once and later runs are offline. A per-PR cap (200 files, 20 MB).
3. Two ways in: `prtool files fetch --snapshot <dir> <path>...` (explicit, used by the agent), and in the viewer an on-demand fetch only when started with `prtool serve --allow-fetch`. Without the flag the viewer shows "not fetched" with the exact command, and `serve` keeps its promise that nothing leaves the machine.
4. The viewer treats fetched text like all untrusted text: control and bidi characters replaced, rendered as text, highlighted, never executed.

This needs Faramir's review and a threat-model entry before it is built: a new egress path from the local server, even if gated and allowlisted. Phase 1 does not depend on it.

## Phases

1. **No egress.** Schema 1.2 and validator rules, `prtool rabbit-hole`, the author prompt, server routes for code views of the snapshot's files, the app (routes, breadcrumbs, Dive, tree section, Seen marks, temporary trails). Stops can be anywhere in a file the PR touched (the snapshot has both full sides).
2. **Unchanged files.** The contents read, `prtool files fetch`, `--allow-fetch`, context files in the validator and the app.
3. **Sharing and links.** Rabbit holes through the shared story store, `rabbit://` links, and hooks for Exp 5 (symbol resolution).

## Open points

- Is the depth model (a stack with "up") the right shape, or should a hole be a tree of alternatives?
- Is a separate `rabbitHoles` array right, rather than extending `tours`?
- Is the gated `--allow-fetch` flag acceptable for on-demand reads, or must the viewer fetch without a flag?

## Success (Exp 4, adapted)

Every stop of every agent-made trail resolves. A reviewer can explain a PR's core change after following the trails on at least 3 of 4 PRs, and gets back to the origin from the deepest stop in one action.
