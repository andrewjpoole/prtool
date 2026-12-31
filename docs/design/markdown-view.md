# Rendered Markdown in the file and diff views

Status: built in `web/` (no server change). Review aid only; not regulatory guidance.

## Goal

Markdown is easier to read rendered, tables especially. For `.md`, `.markdown` and `.mdx` files the viewer shows a rendered view by default, with a switch back to the raw text, and for diffs a rendered change view that highlights what changed, down to words, whitespace and table cells.

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Switches | `Raw / Rendered` (default Rendered, `localStorage` `prtool.md.view`); `Side-by-side / Inline` (default Side-by-side, `prtool.md.layout`, only in Rendered mode and only for diffs). One preference for the whole app, shown on each markdown card. | One choice, not one per card. Raw keeps the existing diff and every raw feature. |
| Renderer | `marked` 18.4.5, exact version. | Zero dependencies, GFM (tables, task lists, strikethrough) built in, no `eval`, and its lexer returns one token per block with its raw source, so each block keeps its line range and tables arrive as cells. Measured: 72.7 kB minified, 23.4 kB gzipped, shipped in the main chunk (it is not code-split; the viewer is a local tool, so the load cost is small). `markdown-it` is also good but pulls in six packages and is larger; `remark` needs the whole unified tree. |
| Trust | Output is untrusted PR content. Raw HTML in markdown is never passed through: it is shown as text. Two layers: (1) our own `marked` renderer escapes every text, turns images into a placeholder, only emits `<a href>` for `http(s)` URLs without spaces or control characters, and drops everything else to inert text with the target in a tooltip; (2) the HTML string is parsed with `DOMParser` (an inert document) and rebuilt into the page element by element from an allowlist of tags and attributes (no `style`, no `on*`, no `src`, no `srcset`, no `data:`). No `innerHTML`, no `eval`, CSP unchanged. | Defence in depth without adding DOMPurify. Layer 1 is a pure function and unit-tested with XSS payloads; layer 2 is checked in the browser by the e2e tests. |
| Images | Never loaded. A placeholder shows the alt text; the address is in the tooltip as text. | A remote image is a tracking and exfiltration channel. Relative images that resolve in the snapshot are a later option. |
| Links | `http(s)` open in a new tab with `rel="noopener noreferrer nofollow"`; anything else (relative, `mailto:`, `javascript:`) is inert text with the target in the tooltip. A changed link target is marked even when the text is the same. | Safe by default, still useful. |
| Code fences | Plain at first, then highlighted with the existing Shiki tokenizer when the language is known. A fence that changed in a diff keeps word marks and is not recoloured. | Reuses what exists; avoids fighting the marks. |
| What is diffed | A diff card holds one hunk, so the old text is its context and removed lines, and the new text is its context and added lines. Whole files are not fetched. | Works for every card, cached or not. Trade-off: blocks cut by the hunk edge (3 lines of context) can look partial. An added file is all-new blocks, a deleted file all-old. |
| Block alignment | Blocks (heading, paragraph, list, quote, fence, table, rule) are aligned by longest common subsequence on whitespace-normalised text. In the gaps, blocks of the same kind that are similar (or the only pair) are paired as changed; the rest are added or removed. A block whose normalised text is equal but whose source differs is "whitespace only". | Cheap, stable and explainable. |
| Inside a changed block | Word diff on the rendered text (words, punctuation and whitespace runs are tokens). Changed whitespace is marked too, with a visible dot, and a block that only changed in whitespace says so in the UI. | Whitespace is invisible once rendered; a reviewer still needs to see it. |
| Tables | Rows are aligned by LCS on their cells; unmatched rows in a gap are paired by position when they share a cell. Cells are compared one by one, so a changed cell is highlighted, and added or removed rows and columns are marked. In side-by-side the missing rows are blank spacer rows, so both tables stay aligned. | Cell-level changes are the point of rendering tables. |
| Not by colour alone | A glyph in the gutter (`+`, `−`, `~`, `␣`) with an accessible name, underline on insertions, strike-through on deletions, plus colour that works in light and dark. | Accessibility. |
| Review marks | The card's existing "Mark reviewed" is unchanged and applies to the whole hunk, which the card shows in full in either mode. One control per card, because a hunk, not a block, is the unit of review. Line-range marking and the rabbit-hole gutter markers need raw line numbers, so they are Raw only; in Rendered mode a hint says "Switch to Raw to mark lines". A whole-file view that is opened at lines (rabbit-hole stops, `lines=` links) stays Raw, with a note. | Keeps the review model intact and honest. |
| Size | A hunk or file over 2000 lines, or 250 kB, falls back to Raw with a note. Word diffs over very large blocks fall back to a whole-block replace. Rendering only happens for expanded cards. | A 5000-line file must not freeze the page. |

## Not done

- Relative images from the snapshot, footnotes, front matter, MDX components (`.mdx` is rendered as markdown; JSX shows as text).
- Rendering the whole old and new file around a hunk.
