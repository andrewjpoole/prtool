# Bookmarks

A bookmark marks a line or a range of lines in a file to come back to. It is personal state: it never leaves the machine and holds no code, only the file's key, line numbers and the reviewer's own label and note.

## Storage

`reviews/<owner>/<repo>/<n>/bookmarks.json` (gitignored with the rest of `reviews/`, owner-only), kind `prtool-bookmarks`, schemaVersion `1.0`. It is a separate file from `progress.json`, written atomically under the same store lock. Unlike review progress it is not bound to the diff: a story edit, a new fingerprint or a re-fetch does not discard it. Reading is strict (exact members, no repeated member names, every field validated, unique ids, at most 200); a damaged file lists as empty and is moved aside (`bookmarks.stale-<time>.json`) on the next save. Removing a PR (`POST /api/pr/.../remove`) deletes the whole `reviews/<o>/<r>/<n>` directory, so its bookmarks go with it.

## Shape

`{id, path, side, repo, sha, from, to, label, note?, story?, createdAt}`

- `id`: made by the server, `b_` and 12 hex.
- `path`, `side` (`head`|`base`), `repo`, `sha`: the same key as range review and `GET /api/file` (`repo` and `sha` null for a file of the PR, lower-case `owner/repo` and a full SHA for a cached context file).
- `from`, `to`: 1-based, inclusive, `from <= to <= 10,000,000`; one line is `from == to`.
- `label`: 1 to 200 characters, one line. `note`: up to 2000 characters, line breaks and tabs allowed. Control and bidirectional-override characters are refused.
- `story`: the story file name to navigate back to (`name.json`).
- `createdAt`: UTC, `yyyy-MM-ddTHH:mm:ssZ`.

A bookmark is only for lines. On add the file must resolve as `GET /api/file` does (a touched file, or a cached context file), so a bookmark cannot point at nothing; `to` is clamped to the file's last line and `from` after it is refused. The story is not consulted: a bookmark survives the story changing.

## API

- `GET /api/story/...` has `bookmarks` (newest first) next to `reviewed`.
- `GET /api/bookmarks` answers `{prs:[{id:"o/r#n", owner, repo, number, title, bookmarks:[...]}]}` for every listed PR that has bookmarks, most recently bookmarked first (at most 200 PRs), for the landing page.
- `POST /api/bookmarks/<o>/<r>/<n>`, with the other POST routes' guards:
  - `{"op":"add","bookmark":{path,side,repo?,sha?,from,to,label,note?,story?}}` answers `{bookmark,total}`.
  - `{"op":"update","id","label"?,"note"?}` answers `{bookmark}`; a `null` note clears it. Only the label and note change.
  - `{"op":"remove","id"}` answers `{removed:true,total}`.
  - 400 `bad-request` (any other member or shape), 404 (`not-found`: no snapshot or unknown id; `not-fetched`: the file cannot be shown), 409 `limit-reached` (200 per PR). No response contains a path of this machine.
