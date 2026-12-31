# PrStory and ReviewState schemas (v1)

Files:

| File   | What it is  |
|---|---|
| `prstory.v1.schema.json` | JSON Schema (draft 2020-12) for `PrStory`, `$id` `urn:prtool:schema:prstory:1` |
| `reviewstate.v1.schema.json` | JSON Schema for `ReviewState`, `$id` `urn:prtool:schema:reviewstate:1`. It references `$defs` in the PrStory schema by `$id`, so register both schemas with the validator. |
| `examples/prstory.example.json` | A valid story. It passes the schema AND every invariant below when checked against `examples/prstory.example.diff`. |
| `examples/prstory.example.diff` | The diff the example story was built from. It is a reference test vector for HunkRef and the diff fingerprint (section 4). |
| `examples/reviewstate.example.json` | A valid ReviewState for the same PR. |

The JSON Schema checks shape. This document defines the rules the schema cannot express. The validator (`PrTooling.Core`) enforces every `INV-*` rule except consumer rules (INV-RS-4). Each rule has a stable code that the validator reports, and tests assert on those codes. Section 9 says which codes one fault reports. Everything in sections 1 to 9 is normative. "MUST" means the validator rejects the document, except in a consumer rule, where it binds the consumer.

## 1. Versioning

- `schemaVersion` is `MAJOR.MINOR`, where each part is `0` or a decimal number without leading zeros. Each MAJOR has one schema file (`*.v1.schema.json`), and we update that file in place for MINOR changes.
- A MINOR bump can only add optional properties, add enum values to `tag`, or loosen a constraint. Any other change is a MAJOR bump, which needs a new file (`*.v2.schema.json`), a migration and an ADR.
- The schema uses `additionalProperties: false` everywhere. That catches typos and invented fields from LLM producers. The cost is that an older reader rejects a newer MINOR, which we accept because the tool and the schema ship together from one repo.
- Reader rule (**INV-VER-1**): the document is rejected if MAJOR ≠ 1, or if MINOR is greater than the highest MINOR the reader knows. The error tells the user to upgrade the tool. The current highest is `1.2` (1.1 made `producer.redactionPolicyVersion` optional for `retroAuthor`; 1.2 added rabbit holes, section 7.4). MAJOR and MINOR are compared as non-negative integers of any size, so a value too large for a machine integer is still compared correctly: `99999999999999999999.0` has MAJOR ≠ 1 and reports INV-VER-1. INV-VER-1 runs before the schema check (section 9.2), so a `2.0` document reports INV-VER-1, not INV-SCHEMA. A `schemaVersion` that is not in `MAJOR.MINOR` form, including one with a leading zero (`01.0`, `1.00`), is not checked by INV-VER-1 and reports INV-SCHEMA. The same holds when the root has more than one `schemaVersion` member, whatever their values (section 9.2), and when the input is not one well-formed JSON value: a truncated `{"schemaVersion":"2.0",` or a valid object followed by trailing text reports INV-SCHEMA, not INV-VER-1. A reader never takes a version from a document it could not parse.
- C# deserialisation uses `JsonUnmappedMemberHandling.Disallow`, so the C# types and the schema agree on strictness. Where the C# types are stricter than the schema (integer form and range, date-time form), section 9.2 stage 2 states the rule.

## 2. Coordinates: sides, paths, lines

- **Side.** `base` = the file content at `prRef.baseSha`, which is the old side of the diff. `head` = the file content at `prRef.headSha`, the new side.
- **baseSha** is the commit the diff is computed from: the merge base of the base branch and `headSha`. This is what GitHub's PR "Files changed" diff shows. It is not the tip of the base branch. `fetch` records it.
- **Path.** Repository-relative and `/`-separated, as it appears in the diff header after C-style unquoting (git quotes paths that contain special characters) and after removing the `a/` or `b/` prefix. On the base side a file is addressed by its **old** path. On the head side it is addressed by its **new** path. `/dev/null` is never a valid anchor path. Schema `$defs/path` rejects a leading '/', empty segments (including a trailing '/'), '.' and '..' segments, a backslash and control characters; a violation reports INV-SCHEMA. The pattern is ECMA-262, the JSON Schema regex dialect, in which `.` does not match U+2028 or U+2029, so its lookaheads use `[\s\S]` to cover every character. In .NET and Python `$` also matches before a final LF, inside the lookaheads too (so `a/\n`, `.\n` and `a/..\n` are blocked by a lookahead there but not in ECMA). The pattern still gives the ECMA result everywhere except at its final `$`, because the character class rejects LF, so a non-ECMA copy of the pattern must end with `\z` (Core uses the hand-coded `RepoPath` rule instead, checked against committed ECMA vectors). Git never writes a file path with a trailing '/', and the `pr://` grammar (section 7.1) cannot express one, so no anchor addresses a directory.
- **Line numbers** are 1-based. A range `[startLine, endLine]` is **inclusive** at both ends. `startLine == endLine` is a single line.
- **Line count of a file** = the number of LF characters, plus 1 if the file is non-empty and does not end with LF. An empty file has 0 lines. CR is ordinary content and does not count as a line break.
- An anchor without `startLine`/`endLine` addresses the whole file.
- **Anchors are line-based only.** v1 has no column anchors. Line numbers always refer to the **raw** file or diff text. Any text transformation applied before model input must not add or remove line breaks, so line N of the raw text stays line N. Any future column-based anchor must say which text it refers to.

## 3. Diff model (input to the validator)

The validator receives the story and the diff bytes **as stored in the snapshot** (raw, apart from the line-preserving excluded-file replacement; never an LLM-redacted copy). In M0 the diff comes from the snapshot: `fixtures/raw/<owner>/<repo>/<n>/author-visible/diff.patch`.

- **INV-DIFF-1**: the diff fingerprint (section 4) of the diff == `diffFingerprint`.
- **INV-DIFF-2**: the diff parses without error. Hunk header counts must match the hunk body (the default count is 1 when `,count` is omitted). No two file entries have the same `(oldPath, newPath)` pair, so every HunkRef in the diff is unique.
- **INV-DIFF-3**: when the story is validated against a snapshot, the story's `prRef` (`owner`, `repo`, `number`, `baseSha`, `headSha`) equals the snapshot manifest's `prRef` exactly. HunkRefs and the fingerprint are content-blind (section 4), so the SHAs are the only thing that binds a story to content. Without a snapshot (bare diff input) this rule is not checked, and the result says so.

Definitions used below:

- A **file entry** starts at each `diff --git` line. `oldPath`/`newPath` come from the `---`/`+++` lines when present, otherwise from the `rename from`/`rename to` or `diff --git` lines. An entry is an **added file** when it has a `new file mode` line or its `---` path is `/dev/null`, and a **deleted file** when it has a `deleted file mode` line or its `+++` path is `/dev/null`. Added files have `oldPath = /dev/null`, and deleted files have `newPath = /dev/null`, also when the entry has no `---`/`+++` lines (a binary or empty-file add or delete).
- A **hunk** is an `@@ -oS[,oC] +nS[,nC] @@` header plus its body lines. Each body line starts with `' '` (context), `'-'` (deleted), `'+'` (added) or `'\'` (the "No newline at end of file" marker).
- Line numbering inside a hunk: a `'-'` line's base line number = `oS` + the number of `' '` and `'-'` lines before it in the hunk. A `'+'` line's head line number = `nS` + the number of `' '` and `'+'` lines before it. `'\'` lines have no number.
- **Hunk span** on the base side = `[oS, oS + oC - 1]`, which is empty if `oC = 0`. On the head side it is `[nS, nS + nC - 1]`, empty if `nC = 0`.
- **Diff units** are what has to be covered:
  - **Line unit** `(hunkRef, side, line)`: one for each `'-'` line (side `base`) and one for each `'+'` line (side `head`). Context and `'\'` lines are not units.
  - **File unit** `(fileRef)`: one for each file entry that has **zero** line units (binary, pure rename, copy, mode-only change, empty-file add or delete). A file entry with line units has no file unit. If such a file was also renamed, the rename is expressed through `kind: "rename"` on its changes.

## 4. HunkRef and diff fingerprint (algorithm v1)

**Design constraint (security).** Neither the HunkRef nor the diff fingerprint hashes line content. A diff can contain secrets or personal data. An unsalted hash of content that is otherwise known (the rest of a hunk may be sent to an LLM) would let someone brute-force a low-entropy secret, so it is not done. Stories are derived artefacts that may be sent to an LLM (narration) or shared, so they carry no content hashes.

**Hunk ref (`h1-`).** Build the UTF-8 string

```
"prtool-hunkref-v1" LF oldPath LF newPath LF oS "," oC "," nS "," nC LF
```

where `oS,oC,nS,nC` are the four numbers of the hunk header as decimals, with an omitted count written as `1`. The function context after the closing `@@` is excluded. `oldPath`/`newPath` are as defined in section 3, including `/dev/null`. The ref is `"h1-"` followed by the first 16 lowercase hex characters of SHA-256 of that string.

**File ref (`f1-`).** `"prtool-fileref-v1" LF oldPath LF newPath LF status LF`. `status` is the first of these that applies: `binary` (a `Binary files` or `GIT binary patch` line is present), `added`, `deleted`, `renamed`, `copied`, `modeChanged`, `modified`. Then use `"f1-"` + 16 hex characters, as above.

**Diff fingerprint (`dfp1-`).** SHA-256, as lowercase hex prefixed with `dfp1-`, of the UTF-8 string built as follows. Start with `"prtool-diff-fingerprint-v1" LF`. Then, for each file entry in diff order, append `"F" TAB oldPath TAB newPath TAB status LF`. Then, for each hunk of that entry in order, append `"H" TAB oS "," oC "," nS "," nC LF`, followed by the **first character** of every hunk body line concatenated (`' '`, `'+'`, `'-'`, `'\'`), followed by `LF`. Only the shape is hashed: no line content and no function context. Paths cannot contain TAB or LF (schema `path` pattern), so the encoding is unambiguous.

**Who computes refs.** HunkRefs and the fingerprint are always computed by our code over the stored diff. LLM producers never compute refs. The prompt builder labels every hunk with its precomputed ref, and the model copies refs from the prompt.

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
| INV-ANC-1 | For every anchor in the document (change, comment and tour-step anchors): if lines are present, then `startLine ≤ endLine`. |
| INV-ANC-2 | General anchor resolution (comment and tour anchors; change anchors use INV-ANC-3 instead): `path` is the `oldPath` (side base) or `newPath` (side head) of some file entry in the diff. If the snapshot has that file's content for that side, then `endLine ≤ lineCount(file)`. Anchors with lines on an empty file are violations. Anchors cannot name files outside the diff, except a tour `origin` and tour step anchors, which may name a context file (section 7.4, INV-TOUR-4). |
| INV-ANC-3 | A change's anchor: `path` equals the hunk's `oldPath` (side base) or `newPath` (side head). That path MUST NOT be `/dev/null`. If lines are present, the range lies inside the hunk span on that side. For `f1-` changes the anchor has no lines. |
| INV-ANC-4 | `source` (1.2) appears only on a tour `origin` or a tour step anchor. A change anchor or a comment anchor that carries it is a violation, reported at its `/anchor/source`. A `pr://` link has no textual form for `source`, so a link never carries it. |
| INV-KIND-1 | `kind: add` means `units(c)` contains only head-side line units, or the file unit of an added file. `kind: delete` means only base-side line units, or the file unit of a deleted file. "Added" and "deleted" are the section 3 definitions (`oldPath` or `newPath` is `/dev/null`), not the section 4 `status`: a binary added file has status `binary` and is still an added file. |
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
enc-path  = segment *( "/" segment )
segment   = 1*( unreserved / pct-encoded )
unreserved  = ALPHA / DIGIT / "-" / "." / "_" / "~"
pct-encoded = "%" HEXDIG HEXDIG             ; HEXDIG: 0-9 A-F a-f
```

A string that does not match this grammar does not parse (INV-LNK-1). In particular, these are rejected: a raw byte outside `unreserved` in the path (for example `+`, `:`, `@`, a space or a non-ASCII byte), a `%` not followed by two hex digits, `%2F` or `%2f` (an encoded `/`), an empty segment, an empty query, `?side=head`, and any query other than exactly `?side=base`. This list clarifies the rules below (every byte outside `unreserved` is percent-encoded, `/` is never encoded, and `?side=base` is the only query). It names forms that those rules never admitted, so no document that was valid before becomes invalid.

- `headSha` is always the PR head SHA, even for base-side anchors. It names the version of the PR, and the base SHA is implied by it.
- Side: no query string means `head`. `?side=base` means `base`. Nothing else is allowed in v1, including an explicit `?side=head`, so each side has exactly one accepted spelling.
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
| INV-LNK-1 | Every entry in a comment's `links` and every link extracted from its `bodyMarkdown` parses under 7.1 or 7.2 and resolves. A `pr://` link resolves when owner, repo, number and headSha equal the document's `prRef` (cross-PR links are not allowed in v1) and the decoded anchor meets the conditions of INV-ANC-1 and INV-ANC-2. A link is not an anchor in the document: an unresolved link reports INV-LNK-1 only, never INV-ANC-*. A `comment://` or `group://` link resolves when the target id exists. |
| INV-LNK-2 | Every link extracted from `bodyMarkdown` appears in `links`, compared exactly as strings. `links` may contain links that the body does not mention. |
| INV-LNK-3 | `inReplyToId`, if present, names an existing comment other than itself, and reply chains are acyclic. |
| INV-LNK-4 | A comment's `anchor`, if present, satisfies INV-ANC-1 and INV-ANC-2. Reported together with the failing base code (section 9.3). |
| INV-TOUR-1 | Every tour step resolves: `commentId` names an existing comment, `groupId` names an existing group, and `anchor` satisfies INV-ANC-1 and INV-ANC-2 (with context files for tour anchors, section 7.4). An anchor failure is reported together with the failing base code (section 9.3). |
| INV-TOUR-2 | Depth (1.2). A step's effective depth is `depth` or 0 when absent. The first step's effective depth is 0. Each later step's effective depth is at most the previous step's effective depth + 1, and may drop by any amount. Reported at the step's `/depth`. The previous step's declared depth is used even when that step is itself reported. |
| INV-TOUR-3 | A tour's `groupId`, if present, names an existing group. |
| INV-TOUR-4 | A tour's `origin`, if present, resolves like a step anchor (INV-ANC-1 and INV-ANC-2, with context files). Reported at `/tours/i/origin` together with the failing base code (section 9.3). |

### 7.4 Rabbit holes (tours with depth)

Since 1.2 a `tour` can be a *rabbit hole*: a trail that dives into other code and always shows the way back up. There is no second concept in the schema. A tour with none of the 1.2 fields is the old linear tour, and every 1.1 document stays valid. Design and decisions: [`docs/design/rabbit-holes.md`](../design/rabbit-holes.md).

- `tour.summary` (markdown, at most 4000 characters) says what the trail shows. `tour.groupId` shows the trail under that group in the story tree. `tour.origin` (an anchor) is where the reader starts and returns to.
- `tourStep.depth` (0 to 32, default 0) is the step's stack level and `tourStep.note` (markdown, at most 4000) is text for that stop, so a stop needs no separate comment. `depth` and `note` can sit on any of the three step variants.
- **Depth is a stack.** The first step is at depth 0, each later step is at most one level deeper than the one before it, and it may drop by any amount (INV-TOUR-2). "Up" from a stop goes to the previous stop with a smaller depth.
- **Context files.** A tour `origin` or step anchor may name a file the PR did not change, read from the PR's repository at `prRef.headSha`. It resolves only when the context-file lookup returns its text. Such an anchor must have side `head` and must have `startLine` and `endLine` (a whole-file anchor on a context file is not allowed); `endLine` is checked against the text's line count. In-diff files resolve as before, on either side.
- **`anchor.source`** (`owner`, `repo`, `sha`) names a file in another repository at a pinned commit. It is allowed only on a tour `origin` or step anchor (INV-ANC-4). With `source` the anchor resolves only through the context-file lookup for that repository and commit, with side `head` and lines as above, even when the path also appears in the diff.

## 8. ReviewState

| Code | Rule |
|---|---|
| INV-RS-1 | Each `intervals` list is normalised. Every interval has `startLine ≤ endLine`. Intervals are sorted by `startLine`. Consecutive intervals `a` and `b` satisfy `a.endLine + 1 < b.startLine`, so they neither overlap nor touch; touching intervals MUST be merged. |
| INV-RS-2 | `(path, side)` is unique across `reviewedRanges`. |
| INV-RS-3 | If a diff or snapshot for `prRef` is available: `path` resolves as in INV-ANC-2, and the last `endLine ≤ lineCount`. |
| INV-VER-1 | The same version rule as section 1 applies. |

Consumer rule **INV-RS-4** (not a validator check): a ReviewState applies only to `prRef.headSha`. Consumers MUST NOT apply it to another head. Re-mapping (Exp 3, M2) produces a new document. The validator cannot check this, because its ReviewState input (section 9.1) carries no head to compare against. No document violates it and the validator never reports it.

IntervalSet algebra (union, difference, contains) and normalisation are property-tested in M0, and the operations are idempotent. Re-mapping is M2.

## 9. Validator contract (for test authors)

### 9.1 Inputs

- **Story validation:** story JSON (string or bytes), raw diff bytes, optionally the snapshot manifest's `prRef` (required for INV-DIFF-3; `prtool validate --snapshot` always supplies it), and optionally a file-content lookup `(side, path) -> bytes?` for the INV-ANC-2 line-count check. A lookup that returns null means "content unknown", and the line-count check is skipped for that file. Since 1.2, also optionally a context-file lookup `(owner, repo, sha, path) -> bytes?` (section 7.4). For a context file a null result means "not available" and the anchor does not resolve: a context file cannot be checked offline, so it must be fetched before the trail is written.
- **ReviewState validation:** ReviewState JSON, plus an optional diff and an optional file lookup (for INV-RS-3). There is no head-SHA input, which is why INV-RS-4 is a consumer rule.

### 9.2 Stages

Stories run four stages in order. If a stage reports any violation, the validator stops after that stage, because later rules assume a document of a known version, of the right shape, bound to a parseable diff.

**Well-formed input.** The document input is well formed when all of these hold, checked on the input bytes after one leading UTF-8 byte order mark is removed (RFC 8259 section 8.1 allows a parser to ignore it, and the C# reader does the same):

- **Valid UTF-8 throughout.** Every byte of the input is valid UTF-8, including the bytes inside strings and member names, not only the structural characters. Overlong encodings (for example `C0 AF`), encoded surrogates (`ED A0 80` to `ED BF BF`), code points above U+10FFFF, and stray or truncated multi-byte sequences (for example a lone `FF`) are invalid. A JSON reader that checks only tokens does not catch these, so the check runs on the whole input before any scan.
- **Exactly one JSON value** (RFC 8259), optionally surrounded by JSON whitespace.
- **Nesting at most 64 deep.** Objects and arrays nest at most 64 levels, counting the root as level 1. RFC 8259 section 9 lets a parser limit nesting depth; 64 is the default `MaxDepth` of the C# reader (`Utf8JsonReader` and `JsonDocument`). So `{"schemaVersion":"2.0","x":[...]}` with 63 nested arrays under `x` is well formed (and reports INV-VER-1), and with 64 nested arrays it is malformed (65 levels).

Anything else is malformed, and malformed input reports INV-SCHEMA with pointer `""`. Examples: empty or whitespace-only input, a truncated document (`{"schemaVersion":"2.0",`), a second value or other text after the first value (`{...} {...}`, `{...}x`), comments, trailing commas, single-quoted strings, `NaN`, invalid UTF-8 anywhere (`{"schemaVersion":"2.0","x":"<FF>"}`, where `<FF>` is the single byte 0xFF, reports INV-SCHEMA, not INV-VER-1), and nesting deeper than 64. A second leading BOM is malformed. The pointer is `""` because there is no instance node to point at; the parser's byte offset or line and column go in `message`. Malformed input is fail-closed: the validator reports the violation and returns, it never throws, and stages 3 and 4 do not run. A well-formed value whose root is not an object (`[]`, `null`, `"1.0"`) is a shape failure that the schema reports in stage 2, also INV-SCHEMA at `""`.

1. **INV-VER-1.** If the input is well formed and the root is an object whose `schemaVersion` is a string matching `^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$` (`MAJOR.MINOR`, no leading zeros), apply the reader rule in section 1 (MAJOR ≠ 1, or MINOR too new, is a violation), comparing both parts as integers of any size. If `schemaVersion` is absent, is not a string, has any other form (for example `1`, `v1.0`, `01.0` or `1.00`), or appears more than once in the root object (whatever the values, so `"2.0"` then `"1.0"` and `"1.0"` twice alike), this stage reports nothing and stage 2 reports INV-SCHEMA. The same applies to malformed input, even when a supported or unsupported `schemaVersion` can be read before the fault. A reader never picks a version from an ambiguous document. Version goes first because a newer document is expected to fail an older schema, and "upgrade the tool" is the useful message.
2. **INV-SCHEMA.** Malformed input (see "Well-formed input" above), then JSON Schema shape. A duplicate member name in any object, including the root, is malformed JSON for this contract and reports INV-SCHEMA. RFC 8259 leaves duplicate names undefined and parsers differ (first wins or last wins), so the validator detects duplicates in its own JSON load, before the schema check; it never relies on the schema library, which usually keeps the last value.

   Two more rules also apply in this stage, to every well-formed document, whether or not the JSON Schema shape check passes. JSON Schema alone would accept the values they reject. Each reports INV-SCHEMA, and neither is checked by stage 1, so a document whose `schemaVersion` fails INV-VER-1 reports INV-VER-1 only:

   - **Unpaired surrogate escapes.** A `\u` escape of a high surrogate (`\uD800` to `\uDBFF`, either letter case) must be followed at once by a `\u` escape of a low surrogate (`\uDC00` to `\uDFFF`), and a low-surrogate escape may appear only there. Any other surrogate escape, in a string or a member name (`"\ud800"`, `"\udc00"`, `"\udc00\ud800"`, `"\ud800x"`), reports INV-SCHEMA at `""`, like a duplicate member name. RFC 8259 section 8.2 allows such a string in the grammar but leaves its meaning undefined, and the C# reader cannot decode it. It is not malformed under "Well-formed input" (unlike the encoded surrogate bytes `ED A0 80`, which are not UTF-8), so stage 1 runs first: `{"schemaVersion":"2.0","x":"\ud800"}` reports INV-VER-1, and the same document at `1.0` reports INV-SCHEMA. Duplicate member names work the same way, except a repeated root `schemaVersion` (stage 1 above): `{"schemaVersion":"2.0","x":{"a":1,"a":2}}` reports INV-VER-1.
   - **Typed values.** The C# types must be able to hold the document, so these values report INV-SCHEMA at the value's pointer, although the JSON Schema accepts them (it treats `7.0` as an integer, sets no upper bound, and `format` is an annotation only):
     - every value of schema type `integer` (`startLine`, `endLine`, `prRef.number`, `order`) must be written as an integer literal, with no fraction or exponent (`7`, not `7.0` or `7e0`), and must be at most 2147483647;
     - every `format: date-time` value (`generatedAt`, `createdAt`, `updatedAt`) must have the form `YYYY-MM-DDTHH:MM:SS`, then optionally `.` and 1 to 7 digits, then `Z` or `+HH:MM` or `-HH:MM`. It must be a real calendar date with year 0001 to 9999, with hour 00 to 23 and minute and second 00 to 59. The offset is at most 14:00 either way (`-14:00` to `+14:00`, minutes 00 to 59). The instant, converted to UTC, must lie from `0001-01-01T00:00:00Z` to `9999-12-31T23:59:59.9999999Z` inclusive. So `0000-01-01T00:00:00Z`, `2026-01-01T00:00:00+14:01`, `2026-01-01T00:00:00.12345678Z`, `2026-01-01T00:00:00.Z` (a `.` with no digits), `0001-01-01T00:00:00+01:00` and `9999-12-31T23:59:59-01:00` are all rejected. These bounds are what a date-time type with 100-nanosecond precision and years 0001 to 9999 can hold without truncating or failing. This is RFC 3339 `date-time` with three restrictions: `T` and `Z` must be upper case, a leap second (`60`) is not accepted, and seconds and the offset are always required. A value without an offset would be read in the local time zone of the machine, so the same document would mean different instants on different machines.
3. **INV-DIFF-*.** All three rules are evaluated, except that INV-DIFF-1 is not reported when INV-DIFF-2 fails (an unparseable diff has no fingerprint to compare). INV-DIFF-3 is independent of the diff and is reported alongside either.
4. **All remaining invariants**, with the reporting rules in section 9.3.

ReviewState validation runs the same stages 1 and 2, then, if a diff is supplied, INV-DIFF-2 on it (stop on failure), then INV-RS-1 to INV-RS-3. INV-DIFF-1 and INV-DIFF-3 do not apply to ReviewState.

### 9.3 Which codes one fault reports

- **Base and umbrella codes.** INV-LNK-4 (comment anchors), INV-TOUR-1 (tour-step anchors) and INV-TOUR-4 (tour `origin`) restate INV-ANC-1 and INV-ANC-2 for a context. A failing comment, tour-step or tour-origin anchor reports **both** the failing base code or codes (INV-ANC-1 and/or INV-ANC-2) at the anchor's pointer and the umbrella code. A change anchor reports INV-ANC-1 and/or INV-ANC-3, never INV-ANC-2. Both base codes can report for one anchor, because the path is still checked after an INV-ANC-1 failure (see "No cascades"). A `pr://` link is not an anchor in the document: any resolution failure, including an inverted range or a path not in the diff, reports INV-LNK-1 only.
- **No cascades.** A rule is not evaluated against an input (a change, a selection, an anchor or a group) that a rule has already reported as unresolved or malformed. "Already reported" means that the prerequisite rule in one of the bullets below (INV-COV-4, INV-COV-6, INV-ANC-1, INV-GRP-2 or INV-GRP-3) has reported that input, or, for INV-GRP-3, a cycle on the group's parent chain. It does not depend on the order in which an implementation runs the rules. Concretely:
  - A change whose `hunkRef` fails INV-COV-4 has no units, and INV-COV-3, INV-COV-5, INV-ANC-3, INV-KIND-1 and INV-KIND-2 are not evaluated for it. Rules that do not need the diff (INV-ANC-1, INV-COV-6, INV-KIND-3, and INV-COV-7 for an `h1-` ref) still are.
  - A change whose `hunkRef` is an `f1-` ref and that has a `selection` reports INV-COV-6 only for that selection. INV-COV-5 and INV-COV-7 are not evaluated for it, because a file unit has no hunk span. This applies whether or not the `f1-` ref exists in the diff. The change's units are still its file unit (section 5), so the coverage and kind rules evaluate the change as usual.
  - An anchor that fails INV-ANC-1 is not checked against a line count (INV-ANC-2) or a hunk span (INV-ANC-3). Its path is still checked.
  - A group whose `parentId` fails INV-GRP-2 (dangling or self) is left out of the parent graph: INV-GRP-3 does not report it (a cycle needs two or more groups), it is nobody's sibling for INV-GRP-4, and it has no ancestors for INV-GRP-5.
  - INV-GRP-5 is not evaluated for a group whose parent chain reaches an INV-GRP-3 cycle.
  - The converse: a reference to an id that appears more than once (INV-ID-1) counts as resolved, so the rule that follows the reference does not report it. INV-ID-1 reports the fault. The reference is also not followed, because it does not say which of the duplicates it means: a group whose `parentId` is duplicated is left out of the parent graph as for INV-GRP-2 (no INV-GRP-3, nobody's sibling for INV-GRP-4, no ancestors for INV-GRP-5), a comment whose `inReplyToId` is duplicated ends its reply chain for the INV-LNK-3 cycle check, and INV-KIND-3 does not check symmetry against a duplicated `moveCounterpartId`. This holds even when one of the duplicates is the referring node itself. Rules that match ids as strings (INV-GRP-1, INV-GRP-6 children, INV-GRP-7, INV-GRP-8, `comment://` and `group://` links) are unchanged.
- **INV-SCHEMA count.** How many errors a schema library produces for one mistake varies by library. The contract is: a shape failure produces at least one INV-SCHEMA violation, and each has the RFC 6901 pointer of the offending instance node where the library reports one (`""` otherwise). The number of INV-SCHEMA violations is not part of the contract.

### 9.4 Output

- A list of violations `{ code, pointer, message }`. `pointer` is an RFC 6901 JSON Pointer to the offending node, for example `/changes/3/selection/0`. Malformed input (section 9.2) uses pointer `""`. Coverage violations against units that no change covers (INV-COV-1) use pointer `""` and name the hunkRef, side and line in `message`. The order is deterministic: by code, then pointer, then message.
- A document is valid when there are zero violations. There are no warnings in v1.

### 9.5 Data-driven test layout (Samwise, WI-10)

One directory per case, `fixtures/synthetic/validator/<case-name>/`:

| File | Required | Meaning |
|---|---|---|
| `story.json` or `reviewstate.json` | exactly one | The document under test. |
| `diff.patch` | for a story; optional for a ReviewState | Raw diff bytes, byte-exact in git. |
| `expected.json` | yes | `{ "violations": [ { "code": "INV-COV-2", "pointer": "/changes/1" } ] }`. `pointer` is optional per entry. `"violations": []` is a positive case. |
| `case.json` | yes | `{ "description": "...", "exercises": ["INV-COV-5"] }`. `exercises` is required for a positive case and names the codes it proves are not falsely reported. Optional `"malformed": true` marks a case whose document is deliberately not well formed (section 9.2). The corpus harness checks well-formedness by applying the section 9.2 definition to the raw file bytes (BOM removal, whole-input UTF-8 validation, one value, depth 64). It does not use `File.ReadAllText`, which replaces invalid UTF-8 and strips a BOM and so would hide exactly the faults under test. A case without the flag must be well formed; a case with it must be malformed, and its `expected.json` must hold exactly one violation entry, with code INV-SCHEMA (and pointer `""` if a pointer is given). A malformed case is never positive. |
| `snapshot.json` | optional | `{ "prRef": { ... } }`, the snapshot manifest `prRef`. Absent means bare diff input, and INV-DIFF-3 is not checked. |
| `files/<side>/<path>` | optional | The file-content lookup. A file not present returns null (content unknown). |

**Matching rule.** A case passes when (1) the set of distinct codes reported equals the set of codes in `expected.json`, and (2) every expected entry with a `pointer` is matched by a reported violation with that code and pointer. The number of violations per code is not compared (section 9.3; a cycle or an uncovered range may also be reported once per node).

### 9.6 Profiles

Retro-author protocol checks are a separate, opt-in profile (`--profile retro-author`, M1), NOT part of v1 validity: at least one tour, every change has `class` and producer kind `retroAuthor`.
