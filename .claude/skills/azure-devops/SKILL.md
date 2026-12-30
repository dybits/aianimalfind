---
name: azure-devops
description: How the AI Factory syncs with Azure DevOps via az CLI — create User Stories with acceptance criteria, child Tasks, Bugs, branches and Pull Requests linked to work items. Use only if azureDevOps.enabled is true in .claude/factory.json.
---

# Azure DevOps integration

**Prefer the `azure-devops` MCP server** (`mcp__azure-devops__*` tools: work items, repos/PRs, pipelines) when it is
connected; use the az CLI commands below only as a fallback. Running pipelines always requires human approval.

Read `.claude/factory.json`. If `azureDevOps.enabled` is false or `az devops` is not authenticated
(`az account show` fails), **skip silently** and note "ADO sync skipped" in `status.md`.

Set defaults once per run:
```bash
az devops configure --defaults organization=$ORG project=$PROJECT
```

## Story (after Gate 1 / Gate 2)
```bash
az boards work-item create --type "User Story" --title "FEAT-XXX <title>" \
  --area "$AREA" --iteration "$ITERATION" \
  --description "<html summary + link to docs/features/...>" \
  --fields "Microsoft.VSTS.Common.AcceptanceCriteria=<html AC>" "System.Tags=ai-factory;FEAT-XXX" \
  --query id -o tsv
```
Save id into `status.md` → `ado_story_id`. One work item per US-n if the feature has several stories
(parent them under a Feature work item titled with FEAT-XXX).

## Tasks (tech-lead PLAN)
```bash
id=$(az boards work-item create --type Task --title "T1 ..." --query id -o tsv)
az boards work-item relation add --id $id --relation-type parent --target-id $STORY_ID
```

## Bugs (QA FAIL / security findings)
`--type Bug`, title `FEAT-XXX <defect>`, field `Microsoft.VSTS.TCM.ReproSteps`, severity tag, parent = story.

## State
`az boards work-item update --id $ID --state "Active"` (dev start) / `"Resolved"` (PR created) / `"Closed"` (post-merge pass).

## Pull request
```bash
git push -u origin feature/FEAT-XXX-slug
az repos pr create --repository "$REPO" --source-branch feature/FEAT-XXX-slug --target-branch main \
  --title "FEAT-XXX: <title>" --description "$(cat <<'MD'
## Summary ...
## Artifacts
- Story, Architecture, Plan, QA report, Security pre-merge (links to docs/features/...)
MD
)" --work-items $STORY_ID --query pullRequestId -o tsv
```
Save PR id into `status.md`. Check merged: `az repos pr show --id $PR --query status -o tsv` → `completed`.
