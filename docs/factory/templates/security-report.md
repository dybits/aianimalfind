# FEAT-XXX — Security review (pre-merge | post-merge)

**Verdict:** PASS | PASS_WITH_NOTES | BLOCK

## Scope
Commits/diff range, services touched.

## Findings
| ID | Severity (Critical/High/Medium/Low/Info) | Category (OWASP / CWE) | Location | Description | Fix |
|---|---|---|---|---|---|

## Checks performed
- [ ] AuthN/AuthZ on every endpoint, IDOR / ownership
- [ ] Input validation, file upload, SSRF
- [ ] Secrets & config
- [ ] Dependencies (`dotnet list package --vulnerable --include-transitive`)
- [ ] Privacy (location, contact data, logs)
- [ ] Messaging / AI service specifics
