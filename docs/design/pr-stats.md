# PR stats

A collapsible table above the changes that shows where a PR's change is: lines changed per directory and class of change.

## Decisions

| Topic | Decision | Why |
|---|---|---|
| Placement | First block of the main column, below the sticky page header, above the cards. Story page only (not trail or file pages). | The PR description lives inside the sticky header; a table of several rows there would eat the viewport on every scroll. Directly under the header it still reads as "above the changes". |
| Source | Computed client-side (`web/src/lib/stats.ts`, pure, unit-tested) from the story payload the page already has. No server change. | Nothing new to ask for. |
| Rows | Top-level directories of the changed paths; root-level files are "(root)". A `Depth` select (1 default, 2, 3, kept in `prtool.stats.depth`) splits directories (`src/Foo`). Files directly in a directory stay on its own row, so rows never overlap. | See src, tests, docs and .squad at a glance, and drill down on demand. |
| Path of a file | New path (a rename counts once, under it); old path for a delete. | One home per file. |
| Lines changed | Added + removed lines of each hunk, under the class of the change that covers the hunk. A hunk covered by several changes of different classes counts under the most significant one, so each hunk is counted once and columns add up. File-level units (rename without hunks, binary, mode) carry no lines and count toward Files only. | Matches how the viewer already ranks a hunk. |
| Unclassed | A column appears only when some hunk has no classed change. | No empty noise normally. |
| Files | Distinct files touched in the directory. | |
| Share | The directory's lines over the PR's lines. Whole numbers by largest remainder, so they add up to 100%; a non-zero share under 1% reads "<1%" (and takes no part of the 100); a directory with no lines reads 0%. Total row: sums and 100%. A small bar repeats the share. | Rows read as adding up, tiny rows are not hidden as 0. |
| Sorting | Lines descending by default; the column headers are buttons that sort (`aria-sort` set). Ties by name. | Nice to have, cheap. |
| Collapse | A button with `aria-expanded`/`aria-controls`, default open, remembered in `prtool.stats.open`. Collapsed, it still shows one line ("594 lines changed in 26 files"). | |
| Accessibility | A real `<table>` with a caption, `scope` on headers, right-aligned tabular figures. Class columns are named in text; the colour chips are decoration (`aria-hidden`). The bar is decoration; the percentage is text. | Nothing relies on colour. |
| Click a directory to jump or filter | Left out. | The tree and the cards have their own keyboard and scroll model; a safe jump needs a rule for collapsed groups and hidden-reviewed cards. Better as its own slice. |

## Safety

Everything shown is a number or a path rendered as React text. No HTML, no inline style (the bar width is set through CSSOM as a custom property, which the CSP allows).
