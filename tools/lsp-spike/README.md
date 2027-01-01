# LSP spike harness (throwaway)

Measures language servers over stdio for `docs/experiments/lsp-spike.md`. Not in the solution, not in CI, not shipped.

Servers are installed by hand into the gitignored `tools/lsp/` (versions and SHA-256 are in the experiment write-up). Nothing here downloads anything.

```
node tools/lsp-spike/spike.mjs --server csharp-ls|roslyn|roslyn-new|tsls --root <dir> --sites <sites.json> \
  [--solution <file>] [--passes 2] [--fallback-refs 1] [--cold-limit-ms 600000] [--out result.json]
```

- The server runs with a scrubbed environment: PATH, an empty temporary HOME and TMPDIR, `DOTNET_*`, and `NUGET_PACKAGES` pointing at the existing package cache. No tokens.
- `sites.*.json` list the call sites (`needle` finds the line, `token` the column, `expect` the file names that must be in the answer).
- Cold start is the time from process spawn to the first correct answer for site 1.
- Use it only on the public synthetic fixtures (`fixtures/synthetic/lsp/`) and this repository.
