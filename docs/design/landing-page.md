# Viewer landing page: listing and removing PRs

The landing page lists the stories `prtool serve` finds. It does not fetch: a PR is fetched with `prtool fetch`, and its story is written by the host agent (`prtool story path`, then the author prompt). The page tells the user so; nothing in the UI calls `gh` or `git`.

## List

`GET /api/stories` returns `{"stories":[{"id","owner","repo","number","file"}]}`. `id` is the stable per-PR string `owner/repo#n`, the same value `remove` asks the user to confirm. Only stories with a fetched snapshot are listed.

## Remove

`POST /api/pr/<owner>/<repo>/<n>/remove`, body `{"confirm":"<owner>/<repo>#<n>"}`.

- Guards as the other POST routes: login cookie, exact Host, our Origin, same-origin fetch metadata, `application/json`, 8 KB body, a strict route pattern, and a JSON body with exactly one member (a repeated member name is refused).
- `confirm` must equal the route's `owner/repo#n` exactly (case-sensitive, no padding): otherwise 409 `confirm-mismatch` and nothing is deleted. A malformed body is 400 `bad-request`.
- It deletes everything for the PR, including review marks: `fixtures/raw/<o>/<r>/<n>` (the snapshot, its `context/` partition, and the `.<n>.context.lock` file beside it), `stories/<o>/<r>/<n>` and `reviews/<o>/<r>/<n>` (`progress.json` and its `progress.stale-*.json` copies). Emptied `<o>/<r>` parents are removed; the roots never are.
- 200 `{"removed":{"snapshot":bool,"stories":int,"reviews":bool}}` (`stories` is the number of story files deleted). 404 `{"status":"not-found"}` when none of the three existed, so a second call is a 404. 500 `{"error":"refused"}` when a target or a parent is a link or not where it should be (nothing is deleted), 500 `{"error":"remove-failed"}` on an I/O error. No response contains a path.
- Safety: the roots are the ones the server was started with, never request input. Owner, repo and number come from the route patterns. A root must be spelled as its own canonical path (a link at the root or at any parent refuses). Each target is reached by directory handles opened with `O_NOFOLLOW | O_DIRECTORY`, one component at a time, and every deletion is relative to those handles (`unlinkat`), so no path is re-resolved. Guarantee: a link swapped in at any time is either refused or removed as a link, never followed, so nothing outside the three roots is deleted. All three chains are opened, and refused if need be, before anything is deleted.
- Locks: the whole removal runs under the review store's lock, and the snapshot is deleted while holding the context-file write lock. A mark that was already in flight when the removal started finds the snapshot gone, writes nothing and answers 404. After removal `/api/stories` does not list the PR and `/api/story`, `/api/file` and the mark routes answer 404.
- Not covered: a concurrent `prtool fetch` of the same PR from another process is not locked against the removal.
