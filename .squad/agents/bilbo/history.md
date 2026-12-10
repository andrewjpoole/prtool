# Bilbo — History

## Core Context

- **Role:** Technical Writer
- **Joined:** 2026-12-09

## Learnings

<!-- Append new learnings below -->

- 2026-12-09: As assigned successor (Gandalf and Faramir locked out), revised the M0 design set to clear Elrond's REJECT (R1-R10) and apply the later user decisions (WI-03 to Legolas; 5 core PRs as the fetch gate; E read-only git fallback into .prtool/git/; F GitHub + Actions; C Claude Code config via ANTHROPIC_BASE_URL / ANTHROPIC_CUSTOM_HEADERS / ANTHROPIC_MODEL, host: the approved LLM gateway host). Edited: docs/M0-plan.md, docs/adr/ADR-0001-solution-layout-and-stack.md, docs/security/threat-model.md, docs/security/redaction-spec.md, .gitignore (*.der, *.crt), .gitattributes (*.diff/*.patch -text). Key outcomes: Scoring split into PrTooling.Scoring (deterministic, no Llm) and PrTooling.Scoring.Judge (Llm + Store.Evaluation, referenced only by Cli); new threat T-CR-7 (read-only git); gitleaks chosen as the M0 secret scan. Recorded two decisions in the inbox: the ">= T, compared as UTC instants" amendment and the gitleaks choice. Schema JSON untouched.
- Learned: Elrond's advisories were only in his review report, not the inbox; when a brief says "list the other advisories", get the report first or say it is missing. Decision C makes header values credentials: every sink list (logs, cache, captures, audit, .squad/) has to name them explicitly, and redirects must not carry them.

- 2026-12-10: WI-00 public hygiene. Moved the user's plan unedited to gitignored docs/private/PLAN.md and gathered every benchmark-specific fact (repo, PR list, per-experiment PR assignments, exit-gate set, gateway host, filled local config) into docs/private/benchmark.md. Genericised tracked PLAN, M0-plan, ADR-0001 (new §2.1 local configuration), threat model and redaction-spec. Allowlists now come only from gitignored prtool.local.json (`allowedRepositories`, `llm.allowedHosts`); committed prtool.example.json has placeholders; no in-code defaults; fail closed with exit 2, and template placeholder values are rejected too.
- Learned: hygiene greps for the org name miss indirect identifiers. PR numbers in prose ("expected for #N"), PR titles, code identifiers from the benchmark repo, internal RFC numbers and domain-specific emulator names all point back to the source. Build a mapping table in the private file (generic wording -> private value) so nothing is lost and reviewers can check each replacement. git grep sees only tracked files, so check new untracked-but-to-be-committed files by hand.
