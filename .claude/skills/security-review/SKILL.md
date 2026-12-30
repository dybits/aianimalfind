---
name: security-review
description: Security review checklist for AIAnimalFind — OWASP Top 10 / ASVS L2 applied to ASP.NET Core 10 microservices, Blazor, image uploads, geo-location privacy, Service Bus, Azure resources and the AI matching service. Use for pre-merge and post-merge security checks.
---

# Security review checklist

Severity: **Critical** (exploitable remotely, data breach/takeover) · **High** (authZ bypass, PII leak, RCE path)
· **Medium** · **Low** · **Info**. Always give file:line, CWE and a concrete fix.

## 1. AuthN / AuthZ
- Every endpoint: `RequireAuthorization(policy)` or `AllowAnonymous()` deliberately. Grep `Map(Get|Post|Put|Delete|Patch)`.
- **IDOR**: listing/photo/message update/delete checks `ownerId == currentUserId` (or role) server-side.
- Admin/moderator endpoints require policy in the API, not only Blazor `[Authorize]`.
- JWT: issuer/audience/lifetime/signing key validated; short access tokens; refresh rotation; Google login state/nonce.
- Identity: lockout, password policy, email confirmation, no user enumeration in login/reset messages.

## 2. Input & output
- FluentValidation on all inputs; max lengths; enum validation; pagination limits.
- No raw SQL with interpolation (`FromSqlRaw` + concatenation). `FromSqlInterpolated`/parameters only.
- Blazor: no `MarkupString` with user content; XSS in descriptions.
- Open redirects in login `returnUrl` (`Url.IsLocalUrl`).

## 3. File uploads (photos)
- Allow-list content types AND verify magic bytes; max size; max count; re-encode images (strip EXIF **GPS**!).
- Random blob names; private container; short-lived read SAS; no user-controlled paths.
- Image decoding lib up to date (ImageSharp/SkiaSharp CVEs). Decompression-bomb limits (max pixels).

## 4. Privacy (GDPR)
- Exact location & phone/email never in public API responses or events; fuzzed location only.
- No PII in logs/telemetry/exception messages. Right to delete propagates (`UserDeleted` event) to all services incl. embeddings.

## 5. Abuse / DoS
- Rate limiting (`AddRateLimiter`) on login, register, create listing, upload, search, messaging.
- Anti-automation on public forms; request size limits; pagination caps; vector search `k` capped.

## 6. Service-to-service & messaging
- Service Bus via Managed Identity, least-privilege (send vs listen). Consumers validate payloads; poison → DLQ.
- Internal endpoints not exposed through gateway; no trust of user-supplied `userId` in bodies — take from token.

## 7. AI / Matching
- Function validates every message (schema, blobName belongs to `photos` container, listing exists); never trusts paths from messages blindly.
- OpenAPI/Scalar UI not publicly exposed in prod (or read-only and without secrets).
- Embedding provider called with server-side keys via Managed Identity; no SSRF (only our blob URLs / bytes).
- Any LLM-generated text (descriptions, tags) treated as untrusted output; prompt-injection via user text cannot trigger actions.
- Cost abuse: per-user quotas for embeddings.

## 8. Secrets, config, dependencies, infra
- `git diff` grep: `(?i)(password|secret|apikey|connectionstring|AccountKey|SharedAccessKey)\s*[:=]` and
  `-----BEGIN .*PRIVATE KEY-----`.
- **Every secret comes from Azure Key Vault** (CLAUDE.md). Any secret value in code, `appsettings*.json`,
  `.bicepparam`, pipeline YAML, tests, docs or logs = **BLOCK**. A new secret read from anywhere other than
  Key Vault (except the documented temporary user-secrets fallback before the vault exists) = High.
  Secret Options values never logged / returned / put in exception messages.
- `dotnet list package --vulnerable --include-transitive` → any High/Critical = BLOCK.
- HTTPS + HSTS, security headers (CSP, X-Content-Type-Options, frame-ancestors), CORS allow-list (no `*` with credentials).
- Azure: Key Vault in RBAC mode (services = `Secrets User` only, no access policies, no secret values in Bicep), Managed Identity, storage `allowBlobPublicAccess=false`, Azure SQL Entra-only auth (`azureADOnlyAuthentication`), min TLS 1.2, firewall restricted to known IPs (no `0.0.0.0` rule unless needed), each service identity limited to its own database, Container Apps ingress only where needed.
- Pipelines: no secrets in YAML, variable groups linked to Key Vault.
