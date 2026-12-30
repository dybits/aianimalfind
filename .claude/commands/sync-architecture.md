---
description: Architect re-syncs docs/architecture/current-state.md with the latest code on main
argument-hint: "[FEAT-XXX — optional, feature that triggered the sync]"
---

Orchestrator. Optional feature: `$ARGUMENTS`
1. Make sure the working tree is clean, then `git switch main && git pull`.
2. Invoke **solution-architect** in `SYNC` mode with `model: sonnet` (Agent tool override; token budget 2026-10-17), pass the feature folder path if given.
3. `UP_TO_DATE` → tell the user and stop.
   `UPDATED` → push `docs/arch-sync-*` branch and create a PR (azure-devops skill if enabled, else print the PR text).
4. Show the user: commit range, sections changed, and any **DRIFT** (code differs from design/ADRs) with a
   suggestion for each (accept → architect writes ADR, or fix → `/feature fix: ...`).
