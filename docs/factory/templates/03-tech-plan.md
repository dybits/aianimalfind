# FEAT-XXX — Technical plan

**Branch:** `feature/FEAT-XXX-<slug>`

## Tasks (vertical slices, in order)
| # | Task | Service/Project | Files (create/modify) | Covers AC | Size | Tests required |
|---|---|---|---|---|---|---|

## Implementation notes per task
### T1 …

## Test plan
Unit (xUnit + Moq): … · bUnit: … · Manual checks: …

## Definition of Done
- [ ] All AC covered by automated tests
- [ ] `dotnet build -warnaserror`, `dotnet test`, `dotnet format --verify-no-changes` green
- [ ] Migrations added & reversible
- [ ] Authorization on every new endpoint
- [ ] OpenAPI 3.0 docs complete for new/changed endpoints (summary, examples, errors) and visible in Scalar
- [ ] Logs/metrics added; no PII in logs
- [ ] Docs / overview updated if contracts changed
- [ ] If the feature changes what is collected, stored, shown, e-mailed, sent to a third party, set as a cookie or kept (and how long): `/privacy` text revised, a new revision appended in `PrivacyPageTests` with the new date, same PR (FEAT-015)
