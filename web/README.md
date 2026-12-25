# prtool review viewer

React + TypeScript + Vite app served by `prtool serve` (from `web/dist`). It talks to the serve JSON API on the same origin; the login token is handled by the browser cookie only.

## Build and test

```sh
cd web
npm ci
npm run typecheck
npm test            # Vitest: markdown, model/scope maths, query, keys, api errors
npm run build       # tsc --noEmit && vite build -> web/dist (no inline script or style)
npm run test:e2e    # Playwright, headless chromium
```

E2E needs the CLI built (`dotnet build` at the repo root) and `web/dist`. Global setup starts
`dotnet run --no-build --project ../src/PrTooling.Cli -- serve --root ../fixtures/synthetic/viewer --port <free>`,
reads the login URL from stdout, and stops that process group afterwards. It deletes
`fixtures/synthetic/viewer/reviews` before and after, and each test starts clean.

To use an already-installed browser: `PW_CHROME=<path to chrome-headless-shell> npm run test:e2e`
(e.g. `~/Library/Caches/ms-playwright/chromium_headless_shell-*/chrome-headless-shell-*/chrome-headless-shell`).
Otherwise run `npx playwright install chromium` once.

## Run against prtool serve

```sh
npm run build
dotnet run --project ../src/PrTooling.Cli -- serve   # open the printed login URL once
```

Dev server with hot reload: `PRTOOL_ORIGIN=http://127.0.0.1:<port> npm run dev`, then open
`http://127.0.0.1:5173/` after visiting the login URL in the same browser (cookies are not port-scoped).

## Code view and tree panel

- Syntax highlighting uses `highlight.js` (core + one lazily loaded grammar per language, each its own chunk in `/assets`). Token colours are CSS classes (`src/styles/highlight.css`); the CSP stays `script-src 'self'; style-src 'self'`. The HTML highlight.js returns is never injected: `src/lib/tokens.ts` parses only `<span class="hljs-...">` and text into React elements. Hunks are tokenised as a head stream and a base stream, over 5000 lines or any line over 3000 characters stays plain text. Languages are chosen by file extension (`src/lib/language.ts`).
- "Wrap lines" (header, saved in `localStorage` `prtool.wrap`) wraps all diffs; off keeps horizontal scroll per card.
- The tree panel hides with the header button or `b`, resizes by dragging its right edge (or arrow keys / Home / End when the handle is focused; double-click resets to 320px). Collapsed state and width are saved in `localStorage` (`prtool.rail.collapsed`, `prtool.rail.width`); below 900px wide it starts collapsed. Only these UI preferences are stored, never anything from a story.
- Long tree labels truncate with an ellipsis and a tooltip; the done/total counts stay visible.

## Keys

`j`/`k` next/previous card, `r` toggle reviewed (then next unreviewed), `Enter`/`o` expand, `h` hide reviewed, `b` hide/show the tree, `1 2 3` views, `?` help.
