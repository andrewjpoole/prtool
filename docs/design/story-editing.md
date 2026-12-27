# Editing a story's groups

Status: built. `prtool story edit` and the editor-agent prompt (`prompts/story-editor.md`). Editing is CLI and agent only: the viewer has no editing UI and the server has no edit endpoints (they were built and removed on purpose: one fewer write path, and an agent plus the CLI covers the need).

## Rules

- **Never in place.** An edit reads a valid story and writes a new file (`<story>.edit-N.json`, or `--out`). It refuses to overwrite anything, including the input.
- **Coverage cannot change.** Operations move changes between groups. They never create, delete or rewrite a change's `hunkRef`, `selection`, `anchor` or `kind`. Only `class`, `reason` and `tags` can be edited on a change.
- **All or nothing.** The operations list is applied in order to a copy. Any refusal discards everything. The result is then run through the full validator against the snapshot (including full hunk coverage and `group://` links in comments) before it is written.
- **One place per change.** Moving a change removes it from where it was (a group's direct list or `ungroupedChangeIds`).
- **Sibling order** is renumbered 0..n-1 after the last operation, keeping relative order.
- **Tours.** Merging or deleting a group re-points tour steps at the target group. Deleting a group a tour uses, with nowhere to move the steps, is refused.

## Usage

```
prtool story edit --story <story.json> --snapshot <fixtures/raw/o/r/n> --ops <ops.json> [--out <new.json>]
```

Exit 0 written, 1 refused or invalid (violations on stdout), 2 usage or I/O error.

## Operations (a JSON array in `ops.json`)

| op | fields | effect |
|---|---|---|
| `createGroup` | `title`, `id?`, `summary?`, `rationale?`, `parentId?`, `changeIds?` | New group, last among its siblings. Listed changes move into it. |
| `updateGroup` | `id`, `title?`, `summary?`, `rationale?` | Edit text. `null` clears summary or rationale. |
| `moveChanges` | `changeIds`, `to?` | Move changes to a group; no `to` means ungrouped. |
| `moveGroup` | `id`, `parentId?` | Re-parent, last among the new siblings; no `parentId` means top level. Cycles refused. |
| `reorderGroups` | `ids`, `parentId?` | Exactly the sibling set, in the new order. |
| `mergeGroups` | `from[]`, `into` | Changes and child groups move into `into`; the sources are removed. |
| `splitGroup` | `id`, `title`, `changeIds`, `newId?`, `summary?`, `rationale?` | Listed direct changes move to a new sibling placed right after the source. |
| `deleteGroup` | `id`, `into?` | Changes and children go to `into`, else to the parent (ungrouped at top level). |
| `reclassify` | `changeIds`, `class` | `significant`, `supporting` or `trivial`. |
| `updateChange` | `id`, `reason?`, `tags?` | `null` clears the reason. Tags must be schema tags or `x-<kebab>`. |
| `addTour` | `tour` | Adds one rabbit hole (a schema 1.2 `tour`: `id`, `title`, `summary?`, `groupId?`, `origin?`, `steps[]`). Unknown keys are refused, at the op and inside the tour, as the story reader does; a step is exactly one of `commentId`, `groupId` or `anchor`, with `depth` and `note` allowed. The `id` must match the id pattern and be unused. `source.owner` and `source.repo` are lower-cased (the context cache key). The story's `schemaVersion` becomes `1.2` (never lowered). A stop in a file the PR did not change must be cached first (`prtool files fetch`); the validator, not the editor, decides that. |
| `removeTour` | `id` | Removes a tour. Refused if there is none with that id. |

`prtool rabbit-hole add` and `remove` build exactly these two ops and go through the same edit path (see `docs/design/rabbit-holes.md`). A refusal on a stop that is not cached (INV-TOUR-1 or INV-ANC-2 under `/tours/`) adds a hint line: fetch the file first.

A group may be empty only while operations are running; at the end every group needs a direct change or a child.

## Not yet

- Splitting a single hunk by line selection (it changes coverage units, so it needs the hunk catalogue and its own coverage proof).
