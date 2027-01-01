# GitHub comments in the viewer

Not regulatory guidance. Status: design agreed with the user; not yet built.

## Goal

See, post, edit and delete GitHub review comments from the viewer, as close to the GitHub PR experience as possible.
Writes go viewer -> `prtool serve` -> `gh`. This is the first time `gh` writes and the first time `serve` calls `gh`, so `docs/safety.md` is updated with the new rules below.

## Decisions (user)

- Write path: browser -> local server -> `gh`. No local-only drafts mode.
- v1 scope: inline line/range comments with threads, replies, edit, delete, resolve/unresolve; PR conversation comments (edit, delete); pending review (add several comments, then submit as Comment / Approve / Request changes); reactions; suggested changes (` ```suggestion ` blocks, rendered as a diff, no apply button in v1 unless cheap).
- Reading: fetched live through `gh`, cached locally with a manual Refresh and a silent background refresh on a timer (default 60 s, paused while the tab is hidden or an editor is open, backs off on errors and rate limits).
- Guardrail: any PR the signed-in `gh` user can comment on. Every outward post shows a confirm step naming the repo, PR number, signed-in login and the exact body. Edit and delete only apply to the user's own comments. Pending-review comments are only visible to their author, so they are confirmed at Submit review, not per comment.

## Hard constraints

1. **Retro-author honesty.** Comments are ground truth for Exp 2 and 3. They are stored in a separate local cache (`reviews/<o>/<r>/<n>/comments.cache.json`, gitignored, 0600), never in `fixtures/raw` snapshots or `stories/`, and never passed to any author command. The story payload still carries no comments; the viewer reads them through new routes.
2. **gh write allowlist.** Extend `GhArgumentPolicy` with an exact, closed set of write shapes. Bodies and all user text are sent as JSON on stdin (`--input -`), never as arguments, so the 512 character argument cap, quoting and flag injection cannot apply to user text. Endpoint paths are built from validated owner, repo, number and numeric ids only. No other write is ever allowed (no merge, close, label, review dismissal, delete of others' comments, repo or branch changes). Keep the existing 67 forbidden-command tests and add write-specific refusals.
3. **Server guards.** All POSTs keep the existing guards (cookie, Origin, fetch metadata, bounded body, strict JSON, exact content type). Add a per-write confirm token: the preview call returns a short-lived single-use nonce bound to (repo, number, operation, body hash); the post call must present it. The server re-checks the signed-in login and that the target comment belongs to it before edit or delete.
4. **Failure honesty.** A GitHub error (422 line not in diff, 403, 404, rate limit, network) is shown to the user verbatim-safe (stderr redaction applies) and nothing is shown as posted unless GitHub confirmed it. No silent retries of writes.
5. **No tokens in the browser.** `gh` keeps its own credentials. prtool never reads or prints them.

## API sketch (Gimli finalises and documents the real contract)

- `GET  /api/comments/<o>/<r>/<n>` -> `{viewer:{login}, fetchedAt, threads:[...], conversation:[...], pendingReview:{id,comments}|null}` (served from cache; `?refresh=1` hits `gh`).
- `POST /api/comments/<o>/<r>/<n>/preview` `{op, ...}` -> `{nonce, target:{repo,number,login}, bodyHtmlSafe?, expires}`.
- `POST /api/comments/<o>/<r>/<n>/op` `{nonce, op, ...}` for ops: `comment-line`, `reply`, `edit`, `delete`, `resolve`, `unresolve`, `conversation-add`, `conversation-edit`, `conversation-delete`, `pending-add`, `pending-edit`, `pending-delete`, `review-submit` (event COMMENT|APPROVE|REQUEST_CHANGES, optional body), `react-add`, `react-remove`.
- Reading and writing use GraphQL (review threads, resolution, pending reviews and reactions need it) through `gh api graphql` with a fixed query set, plus REST where simpler. Variables go in the stdin JSON.
- Line anchoring: GitHub comments anchor to (path, side, line[, start_line, start_side]) on the PR's diff, i.e. the same `side` and line numbers the viewer's hunk rendering already uses. Outdated comments (anchor no longer in the current diff) are listed in a separate "outdated" group with their original context.

## UX (Legolas)

- Thread cards inline under the diff line they anchor to, in the story view and the file page; resolved threads collapse (as GitHub); outdated threads grouped.
- Commenting starts only from the line-selection toolbar (the same selection used for range review and bookmarks): select one or more lines (click, shift-click, Enter), then "Comment on line(s) X-Y". It maps to the side and line of the selection (old side for removed lines) and is disabled with "GitHub only allows comments on lines in the diff." outside every hunk. There is no add control in the gutter. It opens the GitHub-style composer: Write/Preview tabs, markdown rendered with the existing sanitised renderer, "Add single comment" vs "Start a review" / "Add review comment", suggestion button inserting a suggestion block prefilled with the selected lines.
- Review bar (like GitHub's "Finish your review"): pending count, Submit review dialog with event choice. Posting needs no second confirm (preview and op run back to back); only delete asks inline.
- Conversation tab/section above the files with PR-level comments and a composer.
- Edit/delete in a "..." menu on the user's own comments only; delete asks to confirm. Reactions as the GitHub emoji picker row.
- Refresh button plus silent timer refresh with a small "updated 30s ago" hint; never replaces text in an open editor.
- Gutter icon for lines with threads (a read-only filled comment bubble with the shared gutter tooltip; clicking it moves focus to the thread; same fixed-width gutter cell approach as bookmarks and holes, same fixed-width gutter cell approach as bookmarks and holes), toggled with the existing marker controls.
- Everything keyboard-operable and announced via aria-live; no inline script/style (CSP unchanged).

## Out of scope for v1

Apply-suggestion button, dismissing reviews, re-requesting reviewers, editing PR title/description, @mention autocomplete, notifications, GHES hosts (github.com only, as now), image attachments (links only).

## API contract (implemented)

All routes need the login cookie and, for POST, the usual guards (same origin, `Origin`, `Content-Type: application/json`). The PR must be fetched (404 `not-found` otherwise). Errors are `{"error":"<name>","message"?}`. Request bodies for the two POSTs may be up to 4 x 65536 + 8192 bytes. `prtool serve` handles one request at a time, so a gh call (45 s limit) holds the others up.

### GET /api/comments/<o>/<r>/<n>[?refresh=1]

Serves the cache. Only `refresh=1` calls gh (not on HEAD), at most once per 10 s per PR (a second one inside that window answers the cache with `throttled:true`). The viewer's silent timer should use `refresh=1`.

```json
{
  "schemaVersion": "1.0", "kind": "prtool-comments",
  "viewer": {"login": "me"},                  // null until fetched
  "fetchedAt": "2026-12-09T12:00:00Z",        // null until fetched
  "pullRequestId": "PR_kwDO...", "headSha": "<40 hex>",
  "truncated": false,                         // true if GitHub had more than 100 threads, comments per thread or conversation comments
  "threads": [{
    "id": "PRRT_...", "resolved": false, "outdated": false,
    "path": "src/a.cs", "side": "RIGHT",      // LEFT = base, RIGHT = head
    "line": 3, "startLine": null, "startSide": null, "originalLine": 3,   // line is null for an outdated thread: use originalLine
    "canResolve": true, "canUnresolve": false,
    "comments": [{
      "id": "PRRC_...", "databaseId": 101, "author": "me|ghost", "body": "markdown",
      "createdAt": "...", "updatedAt": "...", "canUpdate": true, "canDelete": true,
      "pending": false,                       // true: part of your unsubmitted review
      "reactions": [{"content": "HEART", "count": 2, "viewerReacted": true}]
    }]
  }],
  "conversation": [ /* same comment shape, no pending */ ],
  "pendingReview": {"id": "PRR_...", "comments": [{"id","threadId","path","side","line","startLine","body"}]},   // or null
  "cached": true, "refreshed": false, "throttled": false, "cacheDamaged": false
}
```

Errors: 502 `github-error` (+`message`), 503 `gh-unavailable`, 404 `pr-not-found` (GitHub has no such PR).

### POST /api/comments/<o>/<r>/<n>/preview

Body `{"op": ..., fields}` (below). Answers `{"nonce","op","target":{"repo":"o/r","number":42,"login":"me"},"summary":"...","bodyHtmlSafe"?:"<HTML-escaped body>","expires":"..."}`. The viewer shows target, summary and the body, and on Confirm sends the same fields plus the nonce to `/op`. `bodyHtmlSafe` is escaped text for a `<pre>`, not rendered markdown.

### POST /api/comments/<o>/<r>/<n>/op

Body `{"nonce": ..., "op": ..., the same fields as the preview}`. Answers `{"ok":true,"op","comments":<the GET document, fresh>|null,"refreshError":null|"..."}`. If only the re-read failed, the write still happened (`comments:null`; refresh with GET).

| op | fields (all required unless marked `?`) | gh call |
|---|---|---|
| `comment-line` | `path`, `side` LEFT/RIGHT, `line`, `body`, `startLine?`, `startSide?`, `pending?` bool | REST line comment at `headSha`; with `pending` a graphql pending thread (a pending review is created first if none) |
| `pending-add` | as `comment-line` without `pending` | pending thread |
| `reply` | `threadId`, `body` | REST reply to the thread's first comment |
| `edit` / `pending-edit` | `commentId`, `body` | `updatePullRequestReviewComment` (own comments only; `pending-edit` needs a pending one) |
| `delete` / `pending-delete` | `commentId` | `deletePullRequestReviewComment` (own only) |
| `resolve` / `unresolve` | `threadId` | `resolveReviewThread` / `unresolveReviewThread` (`409 bad-state` if already so or not allowed) |
| `conversation-add` | `body` | `addComment` on the PR |
| `conversation-edit` / `conversation-delete` | `commentId`, `body?` | `updateIssueComment` / `deleteIssueComment` (own only) |
| `review-submit` | `event` COMMENT/APPROVE/REQUEST_CHANGES, `body?` | `submitPullRequestReview` (creates an empty pending review first if none) |
| `react-add` / `react-remove` | `subjectId` (any comment id in the document), `content` THUMBS_UP, THUMBS_DOWN, LAUGH, HOORAY, CONFUSED, HEART, ROCKET, EYES | `addReaction` / `removeReaction` |

`startLine` makes a range (`line` is its last line); `startLine <= line`. Ids come from the GET document and must be in the PR's fresh data.

Statuses: 400 `bad-request` (unknown or missing field, blank body, bad value), 403 `not-yours`, 404 `unknown-target`, 409 `nonce-invalid` (unknown, used, expired, or for different content or PR), 409 `login-changed`, 409 `bad-state`, 502 `github-error`, 503 `gh-unavailable`, 500 `refused` (the gh policy refused; a bug).

One thing to confirm against real GitHub (never tried from here): that `addPullRequestReviewThread` with a pending review id leaves the comment pending, and that the REST line comment accepts `commit_id` equal to the PR head the snapshot was taken from.
