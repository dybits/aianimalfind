---
description: AI Factory — after a feature PR is merged, security check on main + architect syncs current-state.md
argument-hint: FEAT-XXX
---

Orchestrator for `$ARGUMENTS`. Token budget rules (decision 2026-10-17): heavy checks run **once per feature**, not per PR.

1. Read `status.md`. If ADO enabled, verify PR status is `completed` (`az repos pr show`); otherwise ask the user to confirm it's merged.
2. `git switch main && git pull`. Set `stage: security-post`.
3. **Merge-integrity check (orchestrator, every PR, no agent):**
   - `git diff <last reviewed branch commit> <merge commit>` must be empty (merged tree == reviewed tree);
   - no factory files in the tree (`docs/`, `.claude/`, `CLAUDE.md`, `scripts/`, `.mcp.json`);
   - `tools/ci/check-vulnerable-packages.ps1` exit 0; CI result on `main` green (`az pipelines runs list`).
   Record the result in the stage log. Any failure → invoke the security-reviewer (step 4) for this PR.
4. **Security post-merge (agent)** — only for the **last PR of the feature**, or when step 3 failed, or when the PR changed
   infra/auth/dependencies in a way pre-merge did not see. Invoke **security-reviewer** in `POST-MERGE` mode with
   `model: sonnet` (Agent tool override), scope = the whole feature on `main`.
5. **Architecture sync** — only for the **last PR of the feature** (or when the human asks, or a later PR of another
   feature depends on the as-built doc). Set `stage: arch-sync`, invoke **solution-architect** in `SYNC` mode with
   `model: sonnet` (Agent tool override), scope = the whole feature. Intermediate PRs: add one line to `status.md`
   ("arch-sync deferred to final PR").
6. Result:
   - Intermediate PR: integrity check passed → `stage: dev` for the next PR (or `planning`), continue `/build`.
   - Last PR: security PASS / PASS_WITH_NOTES and sync done → `stage: done`; if ADO enabled close the work items; update `docs/features/README.md`.
   - BLOCK → create Bug work items (ADO) or list them, suggest a hotfix feature `/feature fix: ...`, `stage: blocked`.
7. Report the verdicts and artifact paths in ≤6 lines.
