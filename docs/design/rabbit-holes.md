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

The snapshot holds only changed files, and fetch is deliberately blobless with lazy fetch disabled, so other files are not on disk. They come from the GitHub contents read (built; `prtool files`):

- `prtool files fetch --snapshot <dir> [--repo owner/name [--ref <sha>]] <path>...` reads one file at a time with `gh api repos/<owner>/<repo>/contents/<path>?ref=<sha> --method GET -H "Accept: application/vnd.github.object+json"`. The object media type (not the raw one) is used on purpose: for a file it returns `type`, `size` and base64 `content`, and for a directory, symlink or submodule a different `type`, so a JSON file is never mistaken for a directory listing, and a file over 1 MB comes back with no content and is refused by its reported size. `<path>` is percent-encoded by prtool (only `A-Za-z0-9-._~` and `/` stay literal), so it can never carry a space, a colon (gh fills `:owner` placeholders), `?`, `#` or an encoded `..`.
- The default repo is the PR's, at the manifest's `headSha`. `--repo` another repository: with `--ref <40 or 64 lower-case hex sha>` that commit is read; without it, the default-branch head is resolved **once per run** with `gh api repos/<owner>/<repo>/commits/HEAD --method GET -H "Accept: application/vnd.github.sha"` (the bare sha), printed on stderr, and used for every path of the run. A `source: { "owner", "repo", "sha" }` line is printed so the author can paste it into an anchor. A re-run without `--ref` resolves again and can pin a newer commit; use `--ref` to repeat a run (a cached file is then not fetched again and makes no gh call). `--ref` without `--repo` is a usage error; a branch or tag name is never accepted.
- `prtool files list --snapshot <dir>` prints what is cached: `owner/repo`, sha, path, size (tab separated).
- Exit codes: 0 every path fetched or already cached, 1 some path refused (one `refused: <path>: <reason>` line each; a tampered cache stops the run), 2 usage, a refused snapshot, or gh not installed. gh is not asked for a startup check: a missing or signed-out gh shows as its own error on the first read.
- Any repository the signed-in `gh` user can read. This is a deliberate exception to the repository allowlist (T-CR-3) that the user accepted for this read path only: exactly the two argument lists above are exempt (`GhContextRead`), in that order with nothing added (no `--paginate`, `-X`, field, input, host or other header flags; the method is `GET`; the owner and repository pass the `RepositoryName` rules; the ref is a full lower-case hex sha; the path must decode as strict UTF-8, pass the path rule below and be in canonical percent-encoded form). Every other `gh` call keeps the allowlist exactly as before, including on the same repositories. The `gh` client of `files fetch` is allowlisted to the PR's repository only.
- Path rule (`ContextPath`): 1 to 400 characters, no leading or trailing `/`, no empty, `.` or `..` segment, no backslash, no `?` or `#`, no control, bidirectional or line-separator character, no lone surrogate, at most 255 UTF-8 bytes per segment. A path is never normalised: one that fails is refused as written.
- Limits: at most 1 MB per file (checked against the reported size and again on the decoded bytes), text only (a NUL byte or invalid UTF-8 is refused), at most 200 files and 20 MB per snapshot (refused with a message naming the cap). The bytes are stored exactly as returned.
- Cached under `fixtures/raw/<o>/<r>/<n>/context/<owner>/<repo>/<sha>/<path>` with `context/index.json` (`{ "version": 1, "entries": [ { owner, repo, sha, path, size, sha256, fetchedAt } ] }`, replaced atomically). Owner and repository are stored in lower case (GitHub ignores their case); the path keeps its case. Files are 0600 and directories 0700, a link anywhere on the path is refused and the real path of every opened file is checked. It is a separate partition from `author-visible/` and `eval-only/` and is not listed in `manifest.json`, whose format is unchanged. `ContextFiles` (PrTooling.Store) is the only code that touches it; every read is checked against the index entry's size and SHA-256 and a mismatch, a missing listed file or a malformed index is an error (not "absent"). `byte[]? TryRead(owner, repo, sha, path)` has the shape of the validator's context-file lookup, and `validate`, `coverage`, `story edit` and `story render` pass it (the viewer's file route, a later slice, must do the same), so a tour stop in a cached file validates and a stop in an uncached one fails with INV-TOUR-1 and INV-ANC-2. An architecture test pins the partition rules.
- `prtool purge` deletes `fixtures/raw/` and so the context partitions with their snapshots. `prtool fetch --force` replaces the whole snapshot directory and with it its context cache; fetch the context files again.
- Fetched code is untrusted text everywhere it is shown: control and bidi characters replaced, rendered as text, highlighted, never executed. `files fetch` prints no file content.
- Telemetry (activity `prtool.files.fetch.file`): repository, ref, path length, byte count and outcome per file, never content.

## Navigation and URLs

- Story: `/s/<o>/<r>/<n>/<story>.json`. A trail stop: `/s/<o>/<r>/<n>/<story>.json/h/<tour>/<n>` (the step index). A code view of any known file: `/f/<o>/<r>/<n>/<story>.json?path=...&side=head&lines=10-24` (plus `&repo=owner/name&sha=...` for a context file in another repository).
- Each step change is a `pushState`, so Back climbs one step in time. A breadcrumb bar shows the stack from the origin to the current stop. "Up" and "Back to start" go to the stop that is up the stack, or to the origin.
- The viewer serves file text only from the snapshot's touched files and from the context cache, through strict routes, with the same login, Host, Origin and fetch-metadata checks as the rest. A stop whose file is not available shows "not fetched" with the exact `prtool files fetch` command.

### Server API as built

All routes need the login cookie, the exact Host, our Origin (or none) and no cross-site fetch metadata; GET and HEAD only.

- `GET /api/stories` lists only files that parse as a `PrStory` (spec, ops and other JSON in the folder are skipped, never an error). It lists stories that parse but do not validate; the story route reports those.
- `GET /api/story/<o>/<r>/<n>/<file>.json` now also returns `tours` (the story's tours, strings cleaned of control and bidi characters, every other field untouched: `summary`, `groupId`, `origin`, step `depth` and `note`, `anchor.source`).
- `GET /api/file/<o>/<r>/<n>?path=<p>[&side=head|base][&repo=<o/r>&sha=<40 or 64 hex>][&from=<a>&to=<b>]`, no other query keys, none twice. Same resolution as `files show`: a touched file (author-visible, `side` default head) first, then a cached context file (the PR's repository at `headSha` for a head-side path; `repo` + `sha` for another repository or commit). Never eval-only, never `gh`, never the network. Lines come from the shared `FileText` (the same split, sanitising and count as `files show`).
  - 200: `{path, side, repo, sha, totalLines, from, to, truncated, lines:[{n, text}]}`. `repo` and `sha` are `null` for a touched file and the lower-case repository and commit for a context file. Default window is the whole file; at most 5000 lines per response, `truncated: true` when the window was cut (ask for `from=<to+1>` for the rest). An empty file has `totalLines: 0`, `from: 1`, `to: 0`, no lines.
  - 404 `{status:"not-fetched", command:"prtool files fetch --snapshot <dir> [--repo o/r --ref sha] <path>"}` (the real snapshot directory; sanitised); 404 `{status:"not-found"}` for a snapshot that was not fetched.
  - 400 `{status:"bad-request"}`: bad or unsafe path, side, repo or sha (`sha` needs `repo`; another repository needs `sha`; a context file has no base side), bad window (`from`/`to` are 1 to 9 digits, `from <= to`, `from` not after the last line), unknown or repeated query key.
  - 500 `{status:"cache-error"}` (a tampered or malformed context cache) or `{status:"snapshot-error"}`, with no content. File content is never logged.
- The app shell (`index.html`, the app CSP) is also served for `/s/<o>/<r>/<n>/<story>.json/h/<tour>/<step>` and `/f/<o>/<r>/<n>/<story>.json` (the file and lines are in the query, which the app reads). Other paths still 404.

## Review marks

Each stop can be marked **Seen**, stored locally with the other review progress (ids only, never code). A stop whose range overlaps diff hunks also offers "Mark overlapping hunks reviewed". Marking a range of lines as reviewed is a separate, independent mark: see `range-review.md`. Re-mapping and a derived covered view are Exp 3.

## CLI and agent

- `prtool files fetch`: above.
- `prtool files show --snapshot <dir> --path <p> [--side head|base] [--repo owner/name --sha <sha>] [--lines a-b] [--max-lines N] [--json]` (built): prints a file's text as `  12 | text` (right-aligned to at least 4 columns) so an agent, which cannot read the snapshot files (deny rule), can pick anchor lines. It reads a file the PR touched (author-visible partition, default side head) or a cached context file (the PR's own repository at `headSha` when the path is not a touched file but is cached; `--repo` with `--sha` for another one, or the same repository at another commit). It never fetches and never reads eval-only. Control (except tab), bidirectional and Unicode line-break characters become U+FFFD; line structure is kept (lines are split on LF only; one trailing CR is dropped). At most 400 lines per call by default (`--max-lines` 1 to 2000); a last line `[lines 401-1000 of 1000 not shown (...): use --lines 401-800]` says how to get the rest. Line counting is the validator's rule (`TextLines.Count`: LF count, plus 1 if non-empty and no final LF), so the numbers agree with anchor bounds. `--json`: `{path, side, repo, sha, totalLines, from, to, lines:[{n,text}]}`. A file that is not available exits 1 and names the `prtool files fetch ...` command that would make it available; usage errors exit 2.
- `prtool rabbit-hole add --story <f> --snapshot <dir> --spec <tour.json> [--out <file>]` (built): the spec file holds ONE tour object (schema 1.2, at most 256 KB). It builds an `addTour` op and calls the `story edit` Execute path, so the story is validated before and after against the snapshot including the context lookup, `schemaVersion` becomes 1.2, and a NEW `<story>.edit-N.json` is written (never in place, never over an existing file, 0600). `add` never fetches: a stop in a file that is not cached is a refusal (exit 1, the INV-TOUR-1 and INV-ANC-2 lines on stdout) plus a hint line "fetch the file first: prtool files fetch ...". The author runs `files fetch`, checks lines with `files show`, then runs `add` again.
- `prtool rabbit-hole remove --story <f> --snapshot <dir> --id <tour> [--out <file>]` (built): a `removeTour` op through the same path.
- `prtool rabbit-hole list --story <f> [--json]` (built): id, title, group (`-` for none), step count, max depth and the context files the trail depends on (`-` for none; `contextFiles` in `--json`), tab separated. Read-only; needs no snapshot; the story must parse as a PrStory (exit 1 otherwise).
- Exit codes for `rabbit-hole`: 0 ok, 1 refused or invalid (violations on stdout), 2 usage or I/O error.
- `prompts/rabbit-hole-author.md`: an agent picks a changed method, follows the calls (fetching context files with `prtool files fetch` as needed), writes stops with short notes and depth, and runs the CLI.

## Build order

1. Schema 1.2, C# model, validator rules and tests, docs and example. (Core)
2. `prtool files fetch`, the context partition and its reader, and the validator's context lookup wiring. (gh policy, store, CLI)
3. `prtool files show`, `prtool rabbit-hole add/remove/list` (built) and the author prompt, with a dry run on the public PR.
4. Server file route and story JSON, then the app: breadcrumbs, trail routes, tree section under the story, Seen marks.

## Success (Exp 4, adapted)

Every stop of every agent-made trail resolves. A reviewer can explain a PR's core change after following the trails on at least 3 of 4 PRs, and gets back to the origin from the deepest stop in one action.
