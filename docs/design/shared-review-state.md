# Design note: sharing a story across a review team (draft)

Status: draft for discussion. Not an ADR yet; no code implements this. Not regulatory guidance.

## Problem

One person (or a tool run) produces a story for a PR, and may edit it. Every reviewer must see the same
structure. Each reviewer tracks what they have reviewed locally. Review comments go to the PR on GitHub.

## State, owner and home

| State | Owner | Home |
|---|---|---|
| Story: groups, classes, reasons, edits | shared | a GitHub Issue (default), behind `IStoryStore` |
| Reviewed units (progress) | each reviewer | local, gitignored, 0600: `reviews/<owner>/<repo>/<n>/progress.json` |
| Review comments | GitHub | PR review comments via `gh`, posted only on an explicit, confirmed step |

## Why an Issue for the shared story

- The PR diff, and so the `dfp1-` fingerprint, is not touched (a file committed to the branch would change both).
- Access control is the repo's. A Gist is reachable by anyone with its URL, so it is not used for private repos.
- No push access is needed, edits are attributed, and `prtool fetch` does not read it (fetch reads the PR's
  comments, not another issue), so a story can never enter the author-visible or eval-only partitions.
- A human-readable outline in the body lets people without prtool read the structure.

Rejected for now: file on the PR branch (changes the diff), hidden ref (needs push access to refs; kept as the
fallback behind the same interface), Gist (leaves repo access control), PR comment (lands in `eval-only/`).

## Format

One issue per PR, labelled `prtool-story`, titled with the PR reference. The body holds the outline and a pointer.
Each story version is an append-only comment:

- an envelope: `prtool-story/1`, PR ref, `headSha`, `diffFingerprint`, version, part `n` of `m`, SHA-256 of the
  reassembled document;
- the PrStory JSON in a fenced block, chunked to stay under the 65,536-character limit (a 387-unit story is
  roughly 150 KB, so 3 to 4 parts).

The latest complete, valid version for the current head wins. Incomplete, inconsistent or hash-mismatched sets
are ignored and reported.

## Trust

Anyone with write access can edit or add comments, so a pulled story is untrusted input. Every pull goes through
the existing validator (schema, INV-* rules, fingerprint and `prRef` against the fetched snapshot) before it is
used. The renderer already escapes all text. A story is never passed to an LLM as instructions.

## Reviewed state (built)

Progress is kept per unit id (hunk or whole-file unit), bound to the diff by `diffFingerprint`, and holds no code.
It is unit-level because whole-file units (renames, binaries) have no lines, so the line-level `ReviewState`
cannot hold them. A line-level `ReviewState` is derived from it when Exp 3 needs re-mapping. Marking works at five
scopes (hunk, file, story group with its children, change class, everything); the server resolves each scope from
the validated story, never from ids a client sends. A unit belongs to its most significant class. Progress for a
different diff is not applied and is moved aside on the next save.

The same file also holds `reviewedRanges`, line ranges the reviewer marked, independent of the unit marks (progress `schemaVersion` 1.1; see `range-review.md`).

## Staleness

A push to the PR changes the diff, so the story fails INV-DIFF-1. The viewer shows it flagged as stale. A new
story is produced by regrouping. Re-mapping (and `ReviewState` re-mapping, INV-RS-4) is Exp 3, not built.

## Interface (sketch)

- `IStoryStore.Publish(prRef, story)` and `Pull(prRef)`.
- The `gh` wrapper's allowlist currently permits GET only for `api`; publishing needs an explicit, narrow addition
  (issue create and comment create on one repo) and a Faramir review.

## Comments to GitHub

A comment is anchored to path, side and line, which the story anchors already carry. Posting is outward-facing:
show the exact text and target, require confirmation, and post only content the reviewer has seen.

## Interaction

The current page has no script and cannot save state. Marking and posting need `prtool serve` on loopback only:
one origin, a per-run token, an Origin check, and ReviewState saved through the validator. A framework is not
needed to start.

## Open decisions

1. Who may publish or edit the shared story: anyone with write access, or the author and generator only.
2. Whether `prtool serve` is the viewer from now on, or only the page for Exp 1.
3. Chunking versus a compact stored form (drop derivable fields such as `anchor`).
4. Whether Issues are enabled in every repo in scope (enabled in the first target; confirm per repo).
5. Whether the team-shared store (an Issue on the PR's repo) needs any approval beyond the repo's own access control.
