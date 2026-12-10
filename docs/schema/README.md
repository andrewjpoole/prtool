# PrStory and ReviewState schemas (v1)

Files:

| File | What it is |
|---|---|
| `prstory.v1.schema.json` | JSON Schema (draft 2020-12) for `PrStory`, `$id` `urn:prtool:schema:prstory:1` |
| `reviewstate.v1.schema.json` | JSON Schema for `ReviewState`, `$id` `urn:prtool:schema:reviewstate:1`. It references `$defs` in the PrStory schema by `$id`, so register both schemas with the validator. |
| `examples/prstory.example.json` | A valid story. It passes the schema AND every invariant below when checked against `examples/prstory.example.diff`. |
| `examples/prstory.example.diff` | The diff the example story was built from. It is a reference test vector for HunkRef and the diff fingerprint (section 4). |
| `examples/reviewstate.example.json` | A valid ReviewState for the same PR. |

The JSON Schema checks shape. This document defines the rules the schema cannot express. The validator (`PrTooling.Core`) enforces every `INV-*` rule. Each rule has a stable code that the validator reports, and tests assert on those codes. Everything in sections 2 to 8 is normative. "MUST" means the validator rejects the document.

## 1. Versioning

- `schemaVersion` is `MAJOR.MINOR`. Each MAJOR has one schema file (`*.v1.schema.json`), and we update that file in place for MINOR changes.
- A MINOR bump can only add optional properties, add enum values to `tag`, or loosen a constraint. Any other change is a MAJOR bump, which needs a new file (`*.v2.schema.json`), a migration and an ADR.
- The schema uses `additionalProperties: false` everywhere. That catches typos and invented fields from LLM producers. The cost is that an older reader rejects a newer MINOR, which we accept because the tool and the schema ship together from one repo.
- Reader rule (**INV-VER-1**): the document is rejected if MAJOR ≠ 1, or if MINOR is greater than the highest MINOR the reader knows. The error tells the user to upgrade the tool. The current highest is `1.0`.
- C# deserialisation uses `JsonUnmappedMemberHandling.Disallow`, so the C# types and the schema agree on strictness.

## 2. Coordinates: sides, paths, lines

- **Side.** `base` = the file content at `prRef.baseSha`, which is the old side of the diff. `head` = the file content at `prRef.headSha`, the new side.
- **baseSha** is the commit the diff is computed from: the merge base of the base branch and `headSha`. This is what GitHub's PR "Files changed" diff shows. It is not the tip of the base branch. `fetch` records it.
- **Path.** Repository-relative and `/`-separated, as it appears in the diff header after C-style unquoting (git quotes paths that contain special characters) and after removing the `a/` or `b/` prefix. On the base side a file is addressed by its **old** path. On the head side it is addressed by its **new** path. `/dev/null` is never a valid anchor path.
- **Line numbers** are 1-based. A range `[startLine, endLine]` is **inclusive** at both ends. `startLine == endLine` is a single line.
- **Line count of a file** = the number of LF characters, plus 1 if the file is non-empty and does not end with LF. An empty file has 0 lines. CR is ordinary content and does not count as a line break.
- An anchor without `startLine`/`endLine` addresses the whole file.
- **Anchors are line-based only.** v1 has no column anchors. Line numbers always refer to the **raw** file or diff text. Redaction (`docs/security/redaction-spec.md`) never adds or removes line breaks, so line N of the raw text is also line N of the redacted text an LLM sees. Any future column-based anchor must be defined against redacted text, or must say which text it refers to.

## 3. Diff model (input to the validator)

The validator receives the story and the diff bytes **as stored in the snapshot** (raw, apart from the line-preserving excluded-file replacement; never an LLM-redacted copy). In M0 the diff comes from the snapshot: `fixtures/raw/<owner>/<repo>/<n>/author-visible/diff.patch`.

- **INV-DIFF-1**: the diff fingerprint (section 4) of the diff == `diffFingerprint`.
- **INV-DIFF-2**: the diff parses without error. Hunk header counts must match the hunk body (the default count is 1 when `,count` is omitted). No two file entries have the same `(oldPath, newPath)` pair, so every HunkRef in the diff is unique.
- **INV-DIFF-3**: when the story is validated against a snapshot, the story's `prRef` (`owner`, `repo`, `number`, `baseSha`, `headSha`) equals the snapshot manifest's `prRef` exactly. HunkRefs and the fingerprint are content-blind (section 4), so the SHAs are the only thing that binds a story to content. Without a snapshot (bare diff input) this rule is not checked, and the result says so.

Definitions used below:

- A **file entry** starts at each `diff --git` line. `oldPath`/`newPath` come from the `---`/`+++` lines when present, otherwise from the `rename from`/`rename to` or `diff --git` lines. Added files have `oldPath = /dev/null`, and deleted files have `newPath = /dev/null`.
- A **hunk** is an `@@ -oS[,oC] +nS[,nC] @@` header plus its body lines. Each body line starts with `' '` (context), `'-'` (deleted), `'+'` (added) or `'\'` (the "No newline at end of file" marker).
- Line numbering inside a hunk: a `'-'` line's base line number = `oS` + the number of `' '` and `'-'` lines before it in the hunk. A `'+'` line's head line number = `nS` + the number of `' '` and `'+'` lines before it. `'\'` lines have no number.
- **Hunk span** on the base side = `[oS, oS + oC - 1]`, which is empty if `oC = 0`. On the head side it is `[nS, nS + nC - 1]`, empty if `nC = 0`.
- **Diff units** are what has to be covered:
  - **Line unit** `(hunkRef, side, line)`: one for each `'-'` line (side `base`) and one for each `'+'` line (side `head`). Context and `'\'` lines are not units.
  - **File unit** `(fileRef)`: one for each file entry that has **zero** line units (binary, pure rename, copy, mode-only change, empty-file add or delete). A file entry with line units has no file unit. If such a file was also renamed, the rename is expressed through `kind: "rename"` on its changes.

## 4. HunkRef and diff fingerprint (algorithm v1)

**Design constraint (security).** Neither the HunkRef nor the diff fingerprint hashes line content. A diff can contain secrets or personal data. An unsalted hash of content that is otherwise known (the rest of a hunk is sent to the LLM in redacted form) would let someone brute-force a low-entropy secret. That is forbidden by `docs/security/redaction-spec.md` §1.4. Stories are derived artefacts that may be sent to an LLM (narration) or shared, so they carry no content hashes.

**Hunk ref (`h1-`).** Build the UTF-8 string

```
"prtool-hunkref-v1" LF oldPath LF newPath LF oS "," oC "," nS "," nC LF
```

where `oS,oC,nS,nC` are the four numbers of the hunk header as decimals, with an omitted count written as `1`. The function context after the closing `@@` is excluded. `oldPath`/`newPath` are as defined in section 3, including `/dev/null`. The ref is `"h1-"` followed by the first 16 lowercase hex characters of SHA-256 of that string.

**File ref (`f1-`).** `"prtool-fileref-v1" LF oldPath LF newPath LF status LF`. `status` is the first of these that applies: `binary` (a `Binary files` or `GIT binary patch` line is present), `added`, `deleted`, `renamed`, `copied`, `modeChanged`, `modified`. Then use `"f1-"` + 16 hex characters, as above.

**Diff fingerprint (`dfp1-`).** SHA-256, as lowercase hex prefixed with `dfp1-`, of the UTF-8 string built as follows. Start with `"prtool-diff-fingerprint-v1" LF`. Then, for each file entry in diff order, append `"F" TAB oldPath TAB newPath TAB status LF`. Then, for each hunk of that entry in order, append `"H" TAB oS "," oC "," nS "," nC LF`, followed by the **first character** of every hunk body line concatenated (`' '`, `'+'`, `'-'`, `'\'`), followed by `LF`. Only the shape is hashed: no line content and no function context. Paths cannot contain TAB or LF (schema `path` pattern), so the encoding is unambiguous.

**Raw versus redacted text.** HunkRefs and the fingerprint are always computed by our code over the **raw** diff. Redaction preserves line structure and line prefixes, so computing them over the redacted diff gives the same values. Even so, LLM producers never compute refs. The prompt builder labels every hunk with its precomputed ref, and the model copies refs from the prompt.

**Stability (what is and is not guaranteed):**

1. *Deterministic.* The same diff gives the same refs and fingerprint. This is guaranteed and tested.
2. *Unique within a diff.* `(oldPath, newPath)` is unique per file entry and hunk positions within a file entry are distinct, so refs never collide in a valid diff. A collision on the 64-bit truncation is reported as INV-DIFF-2.
3. *Positional.* A ref changes when its hunk moves, for example when a new head adds lines above it. Mapping hunks across heads is Exp 3's diff-of-diffs re-mapping, not ref equality.
4. *Content-blind.* Editing a line in place without changing any hunk header leaves the ref and fingerprint unchanged. The story is bound to content through `prRef.baseSha` and `prRef.headSha`. The fingerprint catches a different diff *generator* or options (context width, algorithm, rename detection), which change the shape.
5. *Not generator-independent.* Different diff options give different hunks. A story is valid only against a diff with the same fingerprint. A canonical diff recipe for real authoring agents is an open question (`docs/M0-plan.md` Q-M0-4).

**Reference vectors** (from `examples/prstory.example.diff`; fingerprint `dfp1-33c2808ba6f498d32532bea242f2870d9261968e85ad96c8c1381073c12c3e8a`):

| File entry | Ref |
|---|---|
| `src/Widgets/WidgetService.cs` hunk `@@ -10,6 +10,8 @@` | `h1-16dadbb3bc3d5a6e` |
| `src/Widgets/WidgetOptions.cs` hunk `@@ -0,0 +1,6 @@` (added file) | `h1-4f018df856fca1c3` |
| `tests/Widgets.Tests/WidgetServiceTests.cs` hunk `@@ -20,3 +20,10 @@` | `h1-a703b888bf673f14` |
| `docs/old-name.md` to `docs/new-name.md` (renamed, 100% similarity) | `f1-d0914e4f56b28a49` |

These vectors come from an independent reference script, and the C# implementation MUST reproduce them. Keep `*.diff` and `*.patch` files byte-exact in git (`-text` in `.gitattributes`, see M0-plan WI-01). CRLF conversion would put a `\r` into the paths parsed from `diff --git` lines.

## 5. Changes and coverage

`units(change)`: the set of diff units a change covers.

- If `hunkRef` is an `f1-` ref, then `units = { that file unit }`.
- If `hunkRef` is an `h1-` ref and `selection` is absent, `units` = every line unit of that hunk.
- If `hunkRef` is an `h1-` ref and `selection` is present, `units` = the line units `(hunk, s, l)` of that hunk for which some range `r` in `selection` has `r.side == s` and `r.startLine ≤ l ≤ r.endLine`.

Invariants:

| Code | Rule |
|---|---|
| INV-ID-1 | `id` values are unique within each collection (`changes`, `groups`, `comments`, `tours`). The same id may appear in different collections. |
| INV-COV-1 | Every diff unit is in `units(c)` for **at least one** change `c` (nothing uncovered). |
| INV-COV-2 | Every diff unit is in `units(c)` for **at most one** change (no double coverage). Together with COV-1, each unit belongs to exactly one change. |
| INV-COV-3 | `units(c)` is non-empty for every change (no empty changes). |
| INV-COV-4 | `hunkRef` names a hunk or file unit that exists in the diff. |
| INV-COV-5 | Every `selection` range has `startLine ≤ endLine` and lies entirely inside the hunk span on its side. A range on a side whose span is empty is a violation. Ranges may include context lines, which contribute no units. |
| INV-COV-6 | `selection` is absent when `hunkRef` is an `f1-` ref. |
| INV-COV-7 | Within one change, no two `selection` ranges on the same side overlap. |
| INV-ANC-1 | For every anchor in the document (changes, comments, tour steps): if lines are present, then `startLine ≤ endLine`. |
| INV-ANC-2 | General anchor resolution (comments, tour steps, pr:// links): `path` is the `oldPath` (side base) or `newPath` (side head) of some file entry in the diff. If the snapshot has that file's content for that side, then `endLine ≤ lineCount(file)`. Anchors with lines on an empty file are violations. v1 cannot anchor to files outside the diff. |
| INV-ANC-3 | A change's anchor: `path` equals the hunk's `oldPath` (side base) or `newPath` (side head). That path MUST NOT be `/dev/null`. If lines are present, the range lies inside the hunk span on that side. For `f1-` changes the anchor has no lines. |
| INV-KIND-1 | `kind: add` means `units(c)` contains only head-side line units, or the file unit of an `added` file. `kind: delete` means only base-side line units, or the file unit of a `deleted` file. |
| INV-KIND-2 | `kind: rename` means the file entry of `hunkRef` has `oldPath ≠ newPath` and neither path is `/dev/null`. |
| INV-KIND-3 | `moveCounterpartId`, if present, names an existing change other than itself. That change has `kind: move`, and its `moveCounterpartId` points back (symmetric). The schema already requires `kind: move` on the change that declares it. |

Consumer rule (not a validator check): a change without `class` is **unclassified**, and viewers and scorers MUST treat it as `significant`. Missing a significant change is the dangerous failure (PLAN Exp 2).

## 6. Groups

Membership: `direct(g)` = `g.changeIds`. The children of `g` are the groups whose `parentId == g.id`. Reading order: sort top-level groups (no `parentId`) by `order`, then walk them depth-first in pre-order, visiting siblings in `order` sequence.

| Code | Rule |
|---|---|
| INV-GRP-1 | Every id in any `changeIds` names an existing change. |
| INV-GRP-2 | `parentId`, if present, names an existing group other than itself. |
| INV-GRP-3 | The parent graph has no cycles: following `parentId` from any group ends at a top-level group. |
| INV-GRP-4 | `order` is unique among siblings. Top-level groups are siblings of each other. |
| INV-GRP-5 | A change in `direct(g)` is not also in `direct(a)` for any ancestor `a` of `g`. A change MAY be in several unrelated groups. |
| INV-GRP-6 | Every group has at least one direct change or at least one child (no empty chapters). |
| INV-GRP-7 | Every id in `ungroupedChangeIds` names an existing change and is not in any group's `changeIds`. |
| INV-GRP-8 | Every change is in at least one group's `changeIds` or in `ungroupedChangeIds`. |

## 7. Links, comments, tours

### 7.1 `pr://` URI

```
pr-uri    = "pr://" owner "/" repo "/" number "@" headSha "/" enc-path [ "?side=base" ] [ "#" range ]
range     = "L" start [ "-L" end ]          ; start, end: decimal, no leading zeros, >= 1
enc-path  = segment *( "/" segment )        ; each segment percent-encoded
```

- `headSha` is always the PR head SHA, even for base-side anchors. It names the version of the PR, and the base SHA is implied by it.
- Side: no query string means `head`. `?side=base` means `base`. No other query parameters are allowed in v1.
- Path encoding: every byte of the UTF-8 path segment outside `A-Z a-z 0-9 - . _ ~` is written as `%XX` with **uppercase** hex. `/` separates segments and is never encoded. Decoding accepts both upper- and lowercase hex.
- No fragment means the whole file. `#L10` means line 10. `#L10-L25` means lines 10 to 25 inclusive.
- **Canonical form** (what formatters MUST emit): uppercase percent-encoding, `?side=base` only for base, `#Ln` when start == end and `#Ln-Lm` otherwise. Parsers also accept `#Ln-Ln`.
- Round-trip properties: `parse(format(a)) == a` for every valid anchor `a`, and `format(parse(u)) == u` for every canonical `u`.
- `Anchor.symbol` is not part of the URI.

### 7.2 Other link schemes

- `comment://<id>` resolves to the comment with that id.
- `group://<id>` resolves to the group with that id.

### 7.3 Link extraction from markdown

Extraction runs over the raw `bodyMarkdown` string. It does not parse markdown, so links inside code spans and fenced blocks are extracted too. A link is every match of:

```
(?:pr|comment|group)://[^\s<>()\[\]"'`]+
```

Trailing punctuation is NOT stripped. Producers MUST NOT put punctuation directly after a bare link. They should use `[text](uri)` instead. A bare `comment://cm1.` is extracted as `comment://cm1.` and fails INV-LNK-1.

| Code | Rule |
|---|---|
| INV-LNK-1 | Every entry in a comment's `links` and every link extracted from its `bodyMarkdown` parses under 7.1 or 7.2 and resolves. A `pr://` link resolves when owner, repo, number and headSha equal the document's `prRef` (cross-PR links are not allowed in v1) and the decoded anchor satisfies INV-ANC-1 and INV-ANC-2. A `comment://` or `group://` link resolves when the target id exists. |
| INV-LNK-2 | Every link extracted from `bodyMarkdown` appears in `links`, compared exactly as strings. `links` may contain links that the body does not mention. |
| INV-LNK-3 | `inReplyToId`, if present, names an existing comment other than itself, and reply chains are acyclic. |
| INV-LNK-4 | A comment's `anchor`, if present, satisfies INV-ANC-1 and INV-ANC-2. |
| INV-TOUR-1 | Every tour step resolves: `commentId` names an existing comment, `groupId` names an existing group, and `anchor` satisfies INV-ANC-1 and INV-ANC-2. |

## 8. ReviewState

| Code | Rule |
|---|---|
| INV-RS-1 | Each `intervals` list is normalised. Every interval has `startLine ≤ endLine`. Intervals are sorted by `startLine`. Consecutive intervals `a` and `b` satisfy `a.endLine + 1 < b.startLine`, so they neither overlap nor touch; touching intervals MUST be merged. |
| INV-RS-2 | `(path, side)` is unique across `reviewedRanges`. |
| INV-RS-3 | If a diff or snapshot for `prRef` is available: `path` resolves as in INV-ANC-2, and the last `endLine ≤ lineCount`. |
| INV-RS-4 | A ReviewState applies only to `prRef.headSha`. Consumers MUST NOT apply it to another head. Re-mapping (Exp 3, M2) produces a new document. |
| INV-VER-1 | The same version rule as section 1 applies. |

IntervalSet algebra (union, difference, contains) and normalisation are property-tested in M0, and the operations are idempotent. Re-mapping is M2.

## 9. Validator contract (for test authors)

- Input: story JSON (string or bytes), raw diff bytes, optionally the snapshot manifest's `prRef` (required for INV-DIFF-3; `prtool validate --snapshot` always supplies it), and optionally a file-content lookup `(side, path) -> bytes?` for INV-ANC-2 line-count checks. ReviewState validation takes the ReviewState JSON plus an optional diff and file lookup.
- Steps: (1) JSON Schema shape (code `INV-SCHEMA`, one violation per schema error), (2) INV-VER-1, (3) INV-DIFF-*, (4) all remaining invariants. If steps 1 to 3 fail, the validator stops and does not run step 4, because later rules assume a well-formed document bound to the right diff.
- Output: a list of violations `{ code, pointer, message }`. `pointer` is an RFC 6901 JSON Pointer to the offending node, for example `/changes/3/selection/0`. Coverage violations against units that no change covers (INV-COV-1) use pointer `""` and name the hunkRef, side and line in `message`. The order is deterministic: by code, then pointer, then message.
- A document is valid when there are zero violations. There are no warnings in v1.
- Data-driven test layout (Samwise, WI-10): `fixtures/synthetic/validator/<case-name>/` contains `diff.patch`, `story.json` and `expected.json` = `{ "violations": [ { "code": "INV-COV-2", "pointer": "/changes/1" } ] }`. The `pointer` field is optional per entry. When it is absent, only the code is compared. A case with `"violations": []` is a positive case.
- Retro-author protocol checks are a separate, opt-in profile (`--profile retro-author`, M1), NOT part of v1 validity: at least one tour, every change has `class`, producer kind `retroAuthor`, and `producer.redactionPolicyVersion` equal to the policy version currently in force.
