# Rabbit holes

Status: decisions made, building. This is Exp 4 ("linkable comments and tours") in its product form.

A **rabbit hole** is a trail through code that starts at a place in the review, dives as deep as it needs to (follow a flow through several methods, into other files and other repositories), and always shows the way back up to where it started.

## Decisions

- Name: **rabbit holes** in the UI, docs and CLI (`prtool rabbit-hole`). In the schema a rabbit hole is a `tour`: there is no second concept. The schema keeps the name `tour` because renaming a field is a major version change.
- **Agent-made only** for now. An agent traces a flow and writes the trail through the CLI. There is no "dive on the fly" in the viewer: temporary exploration is Exp 5 (call-graph navigation), which will cover it better. So the viewer never fetches anything and `prtool serve` stays fully offline.
- Trails live in the story file, and show under their group in the tree in Story mode. Sharing goes through the shared story store when that exists.
- Stops may be in files the PR did not change and in other repositories. `gh` reads them on the fly (see "Context files"). The user decided no separate security review is needed for this read path; the cheap limits below stay.
- Navigation uses ordinary URLs and browser history: Back works, links are shareable.
- No new libraries.

## Model (schema 1.2, additive)

Everything is optional, so every existing tour stays valid and a tour with none of these is the old linear tour.

```
tour      + summary?  (markdown, <= 4000)       what the trail shows
          + groupId?                             show under this story group in the tree
          + origin?   anchor                     where the reader starts; "Back to start" returns here
tourStep  + depth?    (0..32, default 0)         the stack level of this stop
          + note?     (markdown, <= 4000)        text for this stop (so no separate comment is needed)
anchor    + source?   { owner, repo, sha }       a file in ANOTHER repository at a pinned commit
```

- A step is still one of `commentId`, `groupId` or `anchor`; `depth` and `note` can sit on any of them. A step with only an `anchor` and a `note` is the normal rabbit-hole stop.
- **Depth is a stack.** The first step is depth 0. Each next step's depth is at most the previous step's plus 1 (one level deeper at a time) and may drop by any amount (pop back up). "Up" goes to the previous stop with a smaller depth. This covers "follow a flow through several methods, then continue the review from the top".
- **Anchors outside the diff.** Today a comment or tour anchor must name a file in the diff (INV-ANC-2). For a tour's `origin` and step anchors only, the file may instead be a *context file*: present in the snapshot's context cache. The validator then bounds-checks the lines against the cached text. A context file is unverifiable offline, so a stop that points at one that is not cached is invalid: fetch first, then write the trail. Without `source` the file is the PR's own repository at `prRef.headSha`; with `source` it is that repository at that commit.
- `source` is only allowed on a tour's `origin` and step anchors (not on changes, comments or `pr://` links).
- New rules: INV-TOUR-2 depth (first step 0, then at most previous + 1), INV-TOUR-3 `groupId` resolves, INV-TOUR-4 `origin` resolves like a step anchor, INV-ANC-4 `source` only on tour anchors; INV-ANC-2 is relaxed for tour anchors as above. `schemaVersion` `1.2`; INV-VER-1 reads up to 1.2.
- Later: a `rabbit://<tour>/<step>` link scheme so comments can link into a trail.

## Context files

The snapshot holds only changed files, and fetch is deliberately blobless with lazy fetch disabled, so other files are not on disk. They come from the GitHub contents read:

- `prtool files fetch --snapshot <dir> [--repo owner/name [--ref <sha>]] <path>...` calls `gh api repos/<owner>/<repo>/contents/<path>?ref=<sha>` with the raw media type. The default repo is the PR's, at `prRef.headSha`. For another repo with no `--ref` it resolves that repository's default-branch head once and records the SHA, so the trail is pinned and line numbers do not drift.
- Any repository the signed-in `gh` user can read. This is a deliberate exception to the repository allowlist (T-CR-3) that the user accepted for this read path only; every other `gh` use keeps the allowlist.
- Limits that stay: GET only, one fixed endpoint shape, path validated (no `..`, no leading `/`, no control characters, at most 400 characters), at most 1 MB per file, text only (a binary, symlink, submodule or directory is refused), at most 200 files and 20 MB per PR.
- Cached under `fixtures/raw/<o>/<r>/<n>/context/<owner>/<repo>/<sha>/<path>` with an index (`context/index.json`: path, source, SHA-256, size, fetched time). It is a separate partition from `author-visible/` and `eval-only/`, so the manifest and the partition guarantees are untouched. A new reader exposes it; the author-visible reader still reaches nothing else.
- Fetched code is untrusted text everywhere it is shown: control and bidi characters replaced, rendered as text, highlighted, never executed.
- Telemetry records the repo, ref and byte count per fetch, never content.

## Navigation and URLs

- Story: `/s/<o>/<r>/<n>/<story>.json`. A trail stop: `/s/<o>/<r>/<n>/<story>.json/h/<tour>/<n>` (the step index). A code view of any known file: `/f/<o>/<r>/<n>/<story>.json?path=...&side=head&lines=10-24` (plus `&repo=owner/name&sha=...` for a context file in another repository).
- Each step change is a `pushState`, so Back climbs one step in time. A breadcrumb bar shows the stack from the origin to the current stop. "Up" and "Back to start" go to the stop that is up the stack, or to the origin.
- The viewer serves file text only from the snapshot's touched files and from the context cache, through strict routes, with the same login, Host, Origin and fetch-metadata checks as the rest. A stop whose file is not available shows "not fetched" with the exact `prtool files fetch` command.

## Review marks

Each stop can be marked **Seen**, stored locally with the other review progress (ids only, never code). A stop whose range overlaps diff hunks also offers "Mark overlapping hunks reviewed". Line-level review tracking is Exp 3; until then marks are per stop and per unit.

## CLI and agent

- `prtool files fetch`: above.
- `prtool rabbit-hole add --story <f> --snapshot <dir> --spec <file>` and `remove --id <tour>`: write a NEW story version (validated, never in place), the `story edit` pattern, reusing its Execute path. The spec is a tour object; the command sets `schemaVersion` to 1.2.
- `prompts/rabbit-hole-author.md`: an agent picks a changed method, follows the calls (fetching context files with `prtool files fetch` as needed), writes stops with short notes and depth, and runs the CLI.

## Build order

1. Schema 1.2, C# model, validator rules and tests, docs and example. (Core)
2. `prtool files fetch`, the context partition and its reader, and the validator's context lookup wiring. (gh policy, store, CLI)
3. `prtool rabbit-hole add/remove` and the author prompt, with a dry run on the public PR.
4. Server file route and story JSON, then the app: breadcrumbs, trail routes, tree section under the story, Seen marks.

## Success (Exp 4, adapted)

Every stop of every agent-made trail resolves. A reviewer can explain a PR's core change after following the trails on at least 3 of 4 PRs, and gets back to the origin from the deepest stop in one action.
