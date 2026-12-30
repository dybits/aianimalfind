# AI Factory — how to use

## Example
```
/feature I want an admin panel to moderate listings and ban users
```
1. **business-analyst** writes `01-story.md` (epic, stories, Gherkin AC, NFRs, open questions).
   If questions remain, Claude asks you, then BA finalises. → **GATE 1**: you approve / request changes.
2. **solution-architect** writes `02-architecture.md` (services, contracts, data, events, risks, ADRs) and may
   amend the story (logged in its "Changes to story" section). → **GATE 2**: approve & build now / later / change.
3. `/build FEAT-001` (or automatically after gate 2):
   **tech-lead** `03-tech-plan.md` → **developer** code + tests + `04-implementation.md` on `feature/FEAT-001-...`
   → **tech-lead** review `04b-code-review.md` → **qa-engineer** `05-qa-report.md`
   → **security-reviewer** pre-merge `06-security-pre-merge.md` → PR in Azure DevOps.
4. You merge the PR, then `/post-merge FEAT-001` → **security-reviewer** `07-security-post-merge.md`
   → **solution-architect** (SYNC) updates `docs/architecture/current-state.md` from the code on `main`.
5. New Azure resources (from a feature or `/infra <need>`): **azure-infra-engineer** writes Bicep, runs what-if,
   estimates cost and writes `docs/infra/changes/INFRA-NNN-*.md` → **you approve** → it deploys (dev only;
   prod via Azure DevOps pipeline approval). Every mutating `az`/`azd`/Azure MCP call also asks you to confirm.
6. Anytime: `/sync-architecture` re-syncs the as-built doc (e.g. after hotfixes made outside the factory).

## Artifacts per feature
| File | Owner |
|---|---|
| `status.md` | orchestrator |
| `01-story.md` | business-analyst |
| `02-architecture.md` (+ ADRs in `docs/architecture/adr`) | solution-architect |
| `03-tech-plan.md`, `04b-code-review.md` | tech-lead |
| `04-implementation.md` | developer |
| `05-qa-report.md` | qa-engineer |
| `06-security-pre-merge.md`, `07-security-post-merge.md` | security-reviewer |
| `docs/infra/changes/INFRA-NNN-*.md`, `infra/**/*.bicep` | azure-infra-engineer |
| `docs/architecture/current-state.md` (global, as-built) | solution-architect (SYNC) |

## Azure DevOps
Fill `.claude/factory.json` → `azureDevOps`, set `enabled: true`, then once:
`az extension add --name azure-devops && az login && az devops configure --defaults organization=<org> project=<project>`.
With it disabled the factory works purely with markdown + git.

## MCP servers (`.mcp.json`)
| Server | Purpose | Access |
|---|---|---|
| `azure` | Inspect Azure: resources, policies, pricing, best practices, logs | **read-only** (`--read-only`); started via `dnx` (.NET 10 SDK) |
| `azure-devops` | Work items, repos/PRs, pipelines | read/write; pipeline runs ask for approval; started via `npx` (Node.js 20+) |

Both authenticate with your `az login` session. Check with `/mcp` in Claude Code.

## Customising
- Agents: `.claude/agents/*.md` (role, tools, model). Skills: `.claude/skills/*/SKILL.md`. Flow: `.claude/commands/*.md`.
- Templates for artifacts: `docs/factory/templates/`.
