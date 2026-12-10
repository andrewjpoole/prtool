# Work Routing

How to decide who handles what.

## Routing Table

| Work Type | Route To | Examples |
|-----------|----------|----------|
| Architecture, `PrStory` contract/schema, experiment sequencing, ADRs | Gandalf | `PrStory` schema change, milestone plan, form-factor ADR |
| Core, GitHub ingestion, Store, Roslyn analysis, debugger/DAP capture | Gimli | `prtool fetch`, snapshot store, call-graph spike (Exp 5), trace capture (Exp 6) |
| LiteLLM client, retro-author prompts, classifier, narration, evaluation harness | Galadriel | Exp 1 grouping, Exp 2 classification prompts, narration, eval scoring |
| Web API + viewer UI (chapters, diff, breadcrumbs, tour player, range marking) | Legolas | Chapter view, Monaco diff, tour player, range-marking UI |
| Property tests (interval/range logic), validators, golden tests on snapshots | Samwise | Range-tracking property tests, `PrStory` validator tests, golden snapshots |
| PR review gate: security, secrets, coverage-rule integrity, no eval-data leak to author | Elrond | Every PR before merge |
| Threat model for LLM data egress, secret redaction, debugger variable capture | Faramir | Any change touching fixtures or LLM egress; DAP variable capture |
| Experiment write-ups, ADR prose, README | Bilbo | Exp findings, README, docs/ |

**Co-routing rules (from docs/PLAN.md §9):**
- Any change touching fixtures/snapshots or LLM egress also goes to **Faramir** (security review).
- Every code or test change is reviewed by **Elrond** before it is done (never the author).
- Narration claims (Exp 6) and story claims against the diff can be verified by **Fact Checker**.

## Issue Routing

| Label | Action | Who |
|-------|--------|-----|
| `squad` | Triage: analyze issue, assign `squad:{member}` label | Lead |
| `squad:{name}` | Pick up issue and complete the work | Named member |

### How Issue Assignment Works

1. When a GitHub issue gets the `squad` label, the **Lead** triages it — analyzing content, assigning the right `squad:{member}` label, and commenting with triage notes.
2. When a `squad:{member}` label is applied, that member picks up the issue in their next session.
3. Members can reassign by removing their label and adding another member's label.
4. The `squad` label is the "inbox" — untriaged issues waiting for Lead review.

## Rules

1. **Eager by default** — spawn all agents who could usefully start work, including anticipatory downstream work.
2. **Scribe always runs** after substantial work, always as `mode: "background"`. Never blocks.
3. **Quick facts → coordinator answers directly.** Don't spawn an agent for "what port does the server run on?"
4. **When two agents could handle it**, pick the one whose domain is the primary concern.
5. **"Team, ..." → fan-out.** Spawn all relevant agents in parallel as `mode: "background"`.
6. **Anticipate downstream work.** If a feature is being built, spawn the tester to write test cases from requirements simultaneously.
7. **Issue-labeled work** — when a `squad:{member}` label is applied to an issue, route to that member. The Lead handles all `squad` (base label) triage.

## Work Type → Agent

| Work Type | Primary | Secondary |
|-----------|---------|----------|
| Lead / Architect | Gandalf | — |
| Backend Developer | Gimli | — |
| AI / ML Engineer | Galadriel | — |
| Full-Stack Developer | Legolas | — |
| Test Engineer | Samwise | — |
| Code Reviewer | Elrond | — |
| Security Engineer | Faramir | — |
| Technical Writer | Bilbo | — |
