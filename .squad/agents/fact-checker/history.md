# Project Context

- **Project:** evolved-pr-tooling
- **Created:** 2026-12-09

## Core Context

Agent Fact Checker initialized and ready for work.

## Recent Updates

📌 Team initialized on 2026-12-09

## Learnings

Initial setup complete.

- 2026-12-10 WI-14 hash verification: to check a secret's hash without exposing it, regex the raw page HTML (e.g. `[A-Za-z0-9+/]{86}==`) and pipe each match straight into `printf %s | shasum -a 256`. Show surrounding text with the value masked as <KEY88>. Expect NuGet packages.lock.json contentHash values to match the same 88-char base64 pattern, so rule them out by hash, not by eye.
