# Snapshot field allowlist (v1)

M0-plan WI-14 (a). Owner: Faramir. Implemented by Gimli in WI-06/07 (rule 5 in WI-07s) and tested by WI-06 acceptance (h).
Threat model: T-PII-2 (personal data held without need), T-EV-1/T-EV-2 (eval-data leak), T-CR-3 (read-only gh).

This file is the **only** list of GitHub fields that `prtool fetch` may write into a snapshot JSON file.
Changing it needs Faramir's sign-off recorded in `.squad/decisions`.

## Rules

1. **Default deny.** A snapshot JSON file holds exactly the JSON paths listed for it below and nothing else.
   Build each output object by copying listed paths into a new object. Never delete fields from the
   GitHub response and write what is left: a field GitHub adds later would then leak through.
2. **Path syntax.** Paths are dot-separated property names relative to the file's root (or to each element
   when the root is an array). `[]` is the one step that is not a property name: it means "each element of
   this array", and the elements keep only the listed sub-paths. There are **no wildcards**: `*`, `**`,
   `..`, `?` and filter expressions are not allowed, and a path never selects "all fields" of an object.
3. **Missing values.** A listed path that GitHub omits or sends as `null` is written as `null`. The output
   never has extra properties, and the same property names as the GitHub REST response are used.
4. **Never allowed**, whatever a future edit says: any property whose name contains `email`; `name` under
   a commit `author` or `committer`; `commit.verification` (its `payload` is the raw commit object,
   which carries the author and committer emails); `*_url`, `url`, `_links`, `node_id`, `gravatar_id`,
   `reactions`, `body_html`, `body_text`; any user object other than its `login` and `type`.
5. **Email addresses inside kept text.** Before writing, every match of the redaction-spec §3.6 `EMAIL`
   detector (with its allowlist) in these string fields is replaced with
   `[[REDACTED:EMAIL:<id>]]` (id per redaction-spec §2):
   - every kept string in the **author-visible** files (`pr.json` `title` and `body`, `commits.json`
     `commit.message`), as WI-06 acceptance (d) requires no email in the author-visible JSON files
     (`pr.json`, `commits.json`) or the manifest. `author-visible/diff.patch` and `author-visible/files/**`
     are stored raw and are scan-only (redaction-spec E1): an email in code is reported by WI-07s, not removed;
   - `commit.message` in `post-review-commits.json`, because `Co-authored-by:` and `Signed-off-by:`
     trailers are commit author identities and threat model §1.1 item 3 drops those.

   Review, comment and `pr-raw.json` bodies under `eval-only/` stay scan-only (redaction-spec E1).

   **Where rule 5 is applied: WI-07s**, not WI-06 or WI-07. WI-07s applies it in the fetch pipeline
   before anything is written to disk, and builds each placeholder from WI-07s's own scan results for
   that field, so every finding id equals the id in the placeholder that replaced it. Rule 5 depends on
   the §3.6 `EMAIL` detector (delivered by WI-R2) and on the file-backed redaction key provider for the
   §2 ids (delivered by WI-07s). WI-06 and WI-07 write only the paths listed below; they do not replace
   text themselves.
6. **Endpoints.** Every source is a `gh api` GET on the allowlisted repository (T-CR-3). List endpoints are
   fetched with `--paginate` and concatenated into one array.

## Files

### `author-visible/pr.json`

- **Endpoint:** `gh api repos/{owner}/{repo}/pulls/{number}`
- **Root:** object

| JSON path | Why |
|---|---|
| `title` | Story input. |
| `body` | Story input, with the Bugbot block stripped (WI-06) and rule 5 applied. |

### `author-visible/commits.json`

- **Endpoint:** `gh api --paginate repos/{owner}/{repo}/pulls/{number}/commits`
- **Root:** array of commit objects. Only commits that the WI-06 post-review rule marks author-visible.

| JSON path | Why |
|---|---|
| `sha` | Identity; links to the diff. |
| `parents[].sha` | Commit order and merge commits. |
| `commit.message` | Story input; rule 5 applied. |
| `commit.author.date` | Post-review rule (WI-06). |
| `commit.committer.date` | Post-review rule (WI-06). |
| `author.login` | Who wrote it (GitHub login, `null` when the email has no linked account). |
| `committer.login` | As above. |

### `eval-only/pr-raw.json`

- **Endpoint:** `gh api repos/{owner}/{repo}/pulls/{number}`
- **Root:** object

| JSON path | Why |
|---|---|
| `number` | Identity. |
| `title` | Raw title. |
| `body` | Raw body (Bugbot block kept). |
| `state` | Outcome. |
| `draft` | Outcome. |
| `merged` | Outcome. |
| `merged_at` | Timeline. |
| `created_at` | Timeline. |
| `updated_at` | Timeline. Not a body-edit time; see open item F-1. |
| `closed_at` | Timeline. |
| `user.login` | PR author. |
| `user.type` | Bot or user. |
| `base.ref` | Target branch. |
| `base.sha` | Base tip at fetch time (the merge base comes from the compare endpoint, WI-07). |
| `head.sha` | Head commit. |
| `merge_commit_sha` | Outcome. |
| `changed_files` | WI-07 expected file count (truncation check). |
| `additions` | Size. |
| `deletions` | Size. |
| `commits` | Commit count; detects the 250-commit list limit (open item F-2). |
| `labels[].name` | Classification ground truth. |

### `eval-only/reviews.json`

- **Endpoint:** `gh api --paginate repos/{owner}/{repo}/pulls/{number}/reviews`
- **Root:** array of review objects

| JSON path | Why |
|---|---|
| `id` | Identity; joins with review comments. |
| `user.login` | Reviewer (pseudonymise in anything shared, T-PII-2). |
| `user.type` | Bot or user (Bugbot counts towards `T`). |
| `state` | Approved, changes requested, commented, dismissed, pending. |
| `submitted_at` | Post-review rule `T`; `null` for pending reviews. |
| `commit_id` | Which head the review saw. |
| `body` | Ground truth. |

### `eval-only/review-comments.json`

- **Endpoint:** `gh api --paginate repos/{owner}/{repo}/pulls/{number}/comments`
- **Root:** array of review comment objects

| JSON path | Why |
|---|---|
| `id` | Identity. |
| `pull_request_review_id` | Joins with reviews. |
| `in_reply_to_id` | Threading. |
| `user.login` | Commenter. |
| `user.type` | Bot or user. |
| `created_at` | Post-review rule `T`. |
| `updated_at` | Timeline. |
| `path` | Anchor: file. |
| `commit_id` | Anchor: commit the comment is on now. |
| `original_commit_id` | Anchor: commit the comment was made on. |
| `diff_hunk` | Anchor context. |
| `line` | Anchor. |
| `original_line` | Anchor. |
| `start_line` | Anchor (multi-line). |
| `original_start_line` | Anchor (multi-line). |
| `side` | Anchor. |
| `start_side` | Anchor (multi-line). |
| `position` | Anchor (legacy diff position). |
| `original_position` | Anchor (legacy diff position). |
| `subject_type` | Line or file comment. |
| `body` | Ground truth. |

### `eval-only/issue-comments.json`

- **Endpoint:** `gh api --paginate repos/{owner}/{repo}/issues/{number}/comments`
- **Root:** array of issue comment objects

| JSON path | Why |
|---|---|
| `id` | Identity. |
| `user.login` | Commenter. |
| `user.type` | Bot or user. |
| `created_at` | Manifest top-level comment timestamps (WI-07 residual note). |
| `updated_at` | Timeline. |
| `body` | Ground truth. |

### `eval-only/post-review-commits.json`

- **Endpoint:** `gh api --paginate repos/{owner}/{repo}/pulls/{number}/commits`
- **Root:** array of commit objects. Only commits that the WI-06 post-review rule marks eval-only.

| JSON path | Why |
|---|---|
| `sha` | Identity. |
| `parents[].sha` | Commit order. |
| `commit.message` | Ground truth; rule 5 applied. |
| `commit.author.date` | Post-review rule (WI-06). |
| `commit.committer.date` | Post-review rule (WI-06). |
| `author.login` | Who wrote it. |
| `committer.login` | As above. |

## Open items (for Gimli and Gandalf, non-blocking for WI-14)

- **F-1: `bodyEditedAfterReview` has no GET source.** The REST pull object has no body-edit time, and
  `updated_at` changes on any update (merge, label, comment), so it cannot stand in. GraphQL
  `lastEditedAt` would need `gh api graphql`, which the read-only wrapper rejects (POST with `-f`
  fields, T-CR-3). Options: write `bodyEditedAfterReview: null` (unknown) and treat unknown as "edited"
  when deciding what the author may see, or propose a single fixed read-only GraphQL query as a T-CR-3
  change for Faramir's sign-off. This list adds no field for it.
- **F-2: the pull commits endpoint returns at most 250 commits.** If `pr-raw.json` `commits` is greater
  than the number of commits fetched, fetch must fail closed (or use another source agreed with Faramir),
  because a missing commit could be a post-review fixup that then goes unpartitioned.
