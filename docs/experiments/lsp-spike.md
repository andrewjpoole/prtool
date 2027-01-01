# LSP spike (slice 0 of docs/design/lsp.md)

Status: done. One machine (macOS arm64, .NET SDK 10.0.401, Node 24), so numbers are indicative, not benchmarks. Outputs are review aids, not regulatory guidance.

## Question

Which C# language server should slice 1 build on (Roslyn LS or csharp-ls), does `typescript-language-server` meet the bar, and is cold start acceptable? Rule from the plan: Roslyn LS unless csharp-ls is within 20% on resolution and twice as fast to cold start.

## Method

- Harness: `tools/lsp-spike/spike.mjs` (throwaway; see its README). It speaks LSP over stdio, opens files with `didOpen`, and queries `definition`, `references`, `implementation` and `callHierarchy` (`prepareCallHierarchy` then `incomingCalls`).
- Cold start: process spawn until the first correct answer for call site 1 (polled once a second). It does not include `dotnet restore`: both C# targets were already restored, because network use was limited to installing the servers. Restore time was measured in slice 1 (below).
- Latency: each site is queried in pass 1 (first touch) and pass 2 (warm); p50 and p95 are over all sites of a pass, in ms.
- "Resolved" means the answer has no error and contains every expected file (for example an implementation query on an interface must return the implementing files). DI cases are interface-to-implementation queries, including ones made from a call through an interface field and from a `Resolve<IGreeter>()` call.
- Environment for every server: PATH only, empty temporary HOME and TMPDIR, `DOTNET_ROOT`, `DOTNET_CLI_TELEMETRY_OPTOUT`, `DOTNET_ROLL_FORWARD=Major`, `NUGET_PACKAGES` set to the existing package cache. No tokens.
- Targets: (a) `fixtures/synthetic/lsp/cs` (two projects, interfaces with two implementations each, a tiny container standing in for DI, a call chain across projects) and `fixtures/synthetic/lsp/ts` (same shape); 20 sites each, 6 DI. (b) This repository's own `PrTooling.slnx` as the large real solution (about 8 projects, several hundred files); 21 sites, 7 DI. Nothing private was used.
- Sites are in `tools/lsp-spike/sites.*.json`.

## Versions fetched (installed only under the gitignored `tools/lsp/`)

| Server | Version | Source | SHA-256 of the package |
|---|---|---|---|
| csharp-ls | 0.28.0 | nuget.org, `dotnet tool install --tool-path` | `8f815e4f22674106a8244beba07e4b4b062e31528e404aa8489312effb8c0e0c` |
| Roslyn LS (`Microsoft.CodeAnalysis.LanguageServer.osx-arm64`) | 5.0.0-1.25277.114 | nuget.org | `66d2376d737958916f10e943be64229a61f6e4bb8a5f191063a148be26bfab1e` |
| Roslyn LS, newer | 5.4.0-2.26179.14 | Azure DevOps `azure-public/vside/vs-impl` feed | `b8583ea7571767b8b6b157cdbece5aa8945aece55cca151040c747a134052a9d` |
| typescript-language-server | 5.1.3 | npm, `--ignore-scripts`, exact | lockfile integrity `sha512-r+pAcYtWdN8tKlYZPwiiHNA2QPjXnI02NrW5Sf2cVM3TRtuQ3V9EKKwOxqwaQ0krsaEXk/CbN90I5erBuf84Vg==` |
| typescript | 5.9.3 | npm, `--ignore-scripts`, exact | lockfile integrity `sha512-jl1vZzPDinLr9eUt3J/t7V6FgNEw9QjvBPdysz9KfQDD41fQrC2Y4vKQdiaUpFT4bXlb1RHhLpp8wtm6M5TgSw==` |

csharp-ls 0.29.0 and 0.30.0 would not install under this repository's `global.json` (SDK 10.0.401): the packages target .NET 11 only (0.30.0 installed outside the repository with the SDK 11 that is also on this machine). 0.28.0 is the newest that works on SDK 10.

## Results

Latency columns are warm (pass 2) p50 / p95 ms; pass 1 in brackets where it differs a lot. Resolved is out of the site count; DI is out of 6 (fixtures) or 7 (repository). "Native" means no fallback.

| Target | Server | Cold start | p50 / p95 ms | Resolved native | Resolved with references fallback for callers | DI | RSS (process tree) |
|---|---|---|---|---|---|---|---|
| C# fixture | csharp-ls 0.28.0 | 1.7 s | 0.4 / 1.2 (1.3 / 58) | 20/20 | n/a | 6/6 | 242 MB |
| C# fixture | Roslyn LS 5.0.0-1 | 3.5 s | 0.4 / 504 | 15/20 | 20/20 | 6/6 | 348 MB |
| C# fixture | Roslyn LS 5.4.0-2 | 3.0 s | 0.6 / 504 | 15/20 | 20/20 | 6/6 | 512 MB |
| TS fixture | typescript-language-server 5.1.3 | 1.3 s | 0.5 / 1.8 (1.0 / 8.3) | 20/20 | n/a | 6/6 | 587 MB |
| This repo | csharp-ls 0.28.0 | 3.1 s (3.06, 3.11, 3.07, 3.18) | 2.4 / 18 (22 / 166) | 21/21 | n/a | 7/7 | 372 MB |
| This repo | Roslyn LS 5.4.0-2 | 6.1 s (6.0, 7.0, 6.0, 6.1) | 1.9 / 506 (15 / 596) | 17/21 | 21/21 | 7/7 | 548 MB |
| This repo | Roslyn LS 5.0.0-1 | 5.6 s | 1.9 / 505 (19 / 569) | 17/21 | 21/21 | 7/7 | 553 MB |

## Findings and surprises

1. Roslyn LS does not implement call hierarchy (no `callHierarchyProvider`; `textDocument/prepareCallHierarchy` is "method not found") in either version tried. Callers would have to be built from `references` plus `documentSymbol` (to name the enclosing method). The fallback in the harness only checks that the calling files appear.
2. Roslyn LS `references` takes about 500 ms every time (503 to 536 ms on every query, any size of solution), which looks like a fixed wait on the server side. Its definition and implementation answers are as fast as csharp-ls. That sets a floor for callers and references on Roslyn: the plan's "query p95 under 2 s warm" is met, but it is visibly slower.
3. csharp-ls supports call hierarchy and resolved every site natively, including DI (`implementation` from an interface, from a call through an interface field, and from `Resolve<IGreeter>()`).
4. Cold start on the repository: csharp-ls about 3.1 s against Roslyn LS about 6.0 s, a ratio of 1.95 to 2.3 (median about 2.0). On the small fixture the ratio is 1.7 to 1.8. Both are far under the 3 minute target, but neither includes restore.
5. Before a server finishes loading, queries return empty results, not errors. "Ready" therefore cannot be "the first response": Roslyn LS sends `workspace/projectInitializationComplete` (after the custom `solution/open` notification), csharp-ls has no such signal, and typescript-language-server answered a definition with the import alias in the same file until its project had loaded (first wrong answer, then correct). Slice 2's status needs a probe query with a known answer, or the notification where it exists.
6. Both C# servers load the repository's `.slnx` with SDK 10. Roslyn LS needs `DOTNET_ROLL_FORWARD=Major` style roll-forward only on a runtime mismatch; both ran with an empty HOME and no network use on our side. Roslyn LS's per-RID package is 54 to 63 MB; csharp-ls is 21 MB.
7. typescript-language-server uses the most memory (about 590 MB for a 5-file project; tsserver is the bulk). All 20 TS sites resolved, 6/6 DI.
8. Not covered: restore time on a fresh checkout, generated or unbuilt code, a solution that fails to load partly, Windows and Linux, a second TS repository, and any run from a PR worktree (slice 1).

## Decision

By the plan's rule: resolution is not worse (csharp-ls 21/21 native against Roslyn LS 17/21 native), and cold start is about twice as fast on the large solution (1.95 to 2.3 times, 1.7 to 1.8 on the small fixture). That is borderline on the letter of the rule, but the rule assumed equal capability, and Roslyn LS lacks call hierarchy, which is the first use (call-graph navigation), has a 500 ms floor on references, and uses about 1.5 times the memory. Recommendation: csharp-ls 0.28.0 as the default C# server, Roslyn LS kept as a config alternative (same LSP client, callers via references).

Risks of that choice, for slice 1: csharp-ls releases after 0.28.0 need .NET 11, so pinning 0.28.0 means staying behind until the repository moves to SDK 11, and it is a smaller project than the Roslyn LS. If either matters, Roslyn LS with callers built from references and document symbols is the fallback, at the costs above. Confirm this recommendation before slice 1 builds on it.

typescript-language-server 5.1.3 over typescript 5.9.3 meets the bar on the fixture.

## Restore timing (slice 1)

Measured with `prtool lsp prepare --accept-risk --restore` (the real slice 1 path: dedicated bare repository, depth-1 fetch of the head with blobs, checkout, then restore with the cleaned environment: empty HOME/TMPDIR and a fresh NuGet or npm cache inside the session directory, so nothing is warm). Same machine as above, Debug build of prtool, home broadband.

| Target | Step | Wall clock |
|---|---|---|
| This repository's own head (`1aa5a32`, public, 1529 files) | fetch + checkout | 1.3 s |
| Same | `dotnet restore PrTooling.slnx`, empty NuGet cache (whole solution, all test projects) | 5.3 s |
| TypeScript: `package.json` + lockfile of the pinned servers (2 packages), empty npm cache | `npm ci --ignore-scripts` | 1.0 s |

The TypeScript fixture in `fixtures/synthetic/lsp/ts` has no dependencies and no `package-lock.json`, so it has nothing to restore; the row above is a real lockfile with two packages, so it shows the floor (registry round trips), not a large frontend. The C# figure is one sample from a fresh cache (packages come from nuget.org); a solution with many more packages will take longer, and the restore has a 10 minute cap. Treat these as indicative of order of magnitude only.
