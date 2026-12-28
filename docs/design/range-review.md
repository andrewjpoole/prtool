# Range review marks

The reviewer can select a range of lines in a file and mark it Reviewed (and unmark it). Built as a local, additive layer next to the hunk marks. Not regulatory guidance; this is a review aid.

## Where it lives and the version decision

Ranges are stored in the existing local review progress file, `reviews/<owner>/<repo>/<n>/progress.json` (same store, same atomic write, same 0600/0700 and link checks), as a new member `reviewedRanges`. That file is the tool's own local document (`kind: "prtool-review-progress"`); it has no JSON Schema file and is not the shared `ReviewState` export (`reviewstate.v1.schema.json`), which is unchanged. So no schema MAJOR/MINOR bump under `docs/schema/README.md` §1: the progress document's own `schemaVersion` goes from `1.0` to `1.1` (additive, written on every save). The member is optional on read: a file without it, including every 1.0 file, is valid and means no ranges. The reader is strict about the member when present (below).

## Document shape

```json
"reviewedRanges": [
  { "path": "src/A.cs", "side": "head", "repo": null, "sha": null, "ranges": [[2, 5], [9, 9]] },
  { "path": "docs/Notes.md", "side": "head", "repo": "other-org/other-repo", "sha": "<40 or 64 lower-case hex>", "ranges": [[1, 3]] }
]
```

- Lines are 1-based and inclusive. `ranges` is the canonical form: sorted, no overlap, no touching (`prev.to + 1 < next.from`), `1 <= from <= to <= 10,000,000`, never empty (an entry with no ranges is removed).
- Key: `(path, side, repo, sha)`, unique. `repo` and `sha` are both null (a file of the PR itself: a touched file) or both set (a cached context file: lower-case `owner/repo`, full SHA, side `head`). The key is exactly what `GET /api/file` reports for the file, so the PR repo's cached context file at the head SHA is keyed with the repo and head SHA, not null.
- Caps: 500 files, 2000 ranges per file, 20,000 ranges in total. `path` follows the same rule as the file route (repository-relative path rule, or the context path rule).
- Any other member, a bad key, a non-canonical list or an over-cap file makes the whole progress file unreadable, as other tampering does today: nothing is applied (`stale: true`) and the file is moved aside on the next save.
- Bound to the diff by `diffFingerprint` like `reviewedUnits`: progress saved for a different diff, ranges included, is not applied and is moved aside on the next save.

## API as built

Reading: the story payload (`GET /api/story/<o>/<r>/<n>/<file>`) has `reviewedRanges` next to `reviewed`: an array of `{path, side, repo, sha, ranges: [[from, to], ...]}` (empty when none, or when the progress is stale).

Writing: `POST /api/review/<o>/<r>/<n>/ranges`, with the same guards as the unit route (login cookie, exact Host, our Origin, same-origin fetch metadata, `application/json`, 8 KB body, strict route regex) and the same store write, now under one lock so parallel marks all land.

Request: `{"op":"mark"|"unmark","path":"..","side":"head"|"base","repo"?:"owner/repo","sha"?:"<full sha>","from":n,"to":n}` with exactly these members. 400 `bad-request` for an invalid path, side, repo or sha, `repo` without `sha` (or the reverse), `from < 1`, `from > to`, `to` above 10,000,000, wrong types or other members, and for `from` after the file's last line; 400 `limit-reached` when a mark would pass a cap.

The file must resolve as `GET /api/file` does (shared code): a touched file, or a cached context file; otherwise 404 `not-fetched` (with the fetch command) or 404 `not-found` (no snapshot). Ranges are never stored for a file that cannot be shown. `to` is clamped to the file's last line.

Response 200: `{path, side, repo, sha, totalLines, ranges: [[from, to], ...], reviewedLines, totals: {files, ranges, lines}}`. `ranges` is the merged list for that key after the change; `totals` covers the whole PR. `mark` is a union (idempotent, adjacent ranges coalesce); `unmark` is a subtraction (it can split a range; removing the last range removes the entry).

## Independence from hunk marks

Ranges and `reviewedUnits` are separate sets. Marking a range does not change a hunk mark, marking or unmarking a hunk, file, group or class does not change a range, and neither implies the other. A derived "covered" view (a hunk counts as covered when its lines are all in ranges) is Exp 3 work, together with re-mapping ranges across a new head SHA via diff-of-diffs; until then a changed diff discards the ranges.

## Code

Pure logic: `PrTooling.Core.Intervals.LineRanges` (normalise, mark, unmark, clamp, coverage, canonical check) and `ReviewedRanges` (the keyed collection with caps, and the strict reader and writer). Store: `ReviewProgressStore.Update`. Route: `StoryServer.HandleRanges`, sharing `ResolveFile` with the file route.
