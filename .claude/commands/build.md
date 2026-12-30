---
description: AI Factory — build an approved feature (Tech Lead → Dev → Code review → QA → Security pre-merge → PR)
argument-hint: FEAT-XXX
---

You are the **AI Factory orchestrator**. Feature: `$ARGUMENTS`. Read its `status.md` and `.claude/factory.json`.

**Precondition:** both gates ticked in `status.md`. If not → stop and tell the user to run `/feature FEAT-XXX`.
Working tree must be clean (`git status`); otherwise ask the user what to do.

0. **Infrastructure** — if `02-architecture.md` → "Azure resources needed" has rows not yet applied,
   run the `/infra FEAT-XXX` flow (`.claude/commands/infra.md`) **including its human approval gate**.
   Rejected → stop and ask the human. Development may start in parallel only if it does not need the resources.
1. **Plan** — invoke **tech-lead** in `PLAN` mode → `03-tech-plan.md`. `stage: dev`. Set `branch` in status.
2. **Implement** — invoke **developer** in `IMPLEMENT` mode. `BLOCKED` → show reason, ask the user (re-plan via tech-lead or stop).
3. **Code review** — invoke **tech-lead** in `REVIEW` mode.
   `CHANGES_REQUESTED` → developer `FIX` with `04b-code-review.md` → review again. Max `loops.reviewMax`.
4. **QA** — invoke **qa-engineer**. `FAIL` → developer `FIX` with `05-qa-report.md` → (tech-lead REVIEW if production
   code changed significantly) → QA again. Max `loops.qaMax`. If ADO enabled, open Bugs for Blocker/Major defects.
5. **Security pre-merge** — invoke **security-reviewer** in `PRE-MERGE` mode.
   `BLOCK` → developer `FIX` with `06-security-pre-merge.md` → QA re-run (regression) → security again. Max `loops.securityMax`.
6. **Pull request** — final `dotnet build -warnaserror && dotnet test` must be green.
   Push branch and create the PR (azure-devops skill) with: summary, link to every artifact, AC traceability
   table from QA report, security verdict, migration/config notes. If ADO disabled → push and print a PR
   description for the user. `stage: pr`, save `pr_id`.
7. Tell the user: PR is ready for human review/merge; after merge run `/post-merge FEAT-XXX`.

**Token budget rules (decision 2026-10-17):**
- Models: developer, BA, QA, tech-lead run on Sonnet (frontmatter). Opus only for solution-architect DESIGN,
  security-reviewer PRE-MERGE and azure-infra-engineer. Invoke architect SYNC and security POST-MERGE with `model: sonnet`.
- **No separate "delta" re-reviews for small fixes.** After review/QA/security fix rounds the orchestrator verifies the
  fix itself (diff read, gates green, targeted re-check of the finding). A new agent review is needed only when the
  fix changes design, auth/authorization, crypto, input parsing of untrusted data or adds dependencies — then send the
  *same* agent a short delta request (never a fresh full review).
- Prefer resuming an existing agent with SendMessage over starting a fresh one for the same feature.

If any loop limit is reached → `stage: blocked`, summarise what failed and ask the human how to proceed.
Update `status.md` (stage log, loop counters) after every step.
