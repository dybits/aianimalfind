# AIAnimalFind

AI-powered platform for lost and found pets. Users publish lost and found listings; an AI service matches them.
This repository currently contains the solution foundation and the first service, **Auth.Api**: accounts with email and
password, JWT access tokens, rotating refresh tokens and a public key set (JWKS) for other services.

## Prerequisites

- .NET SDK as pinned in `global.json` (`10.0.401`, newer feature bands are accepted).
- Azure CLI (`az`) - only to run Auth.Api against the Azure SQL development database.
- PowerShell 7.3 or newer for the copy-paste commands below (`curl.exe` ships with Windows).
- No Docker is needed: the test suite consists of unit tests only (see [Testing](#testing)).

## Build, test, format

```powershell
dotnet restore AIAnimalFind.slnx --locked-mode
dotnet build AIAnimalFind.slnx -warnaserror
dotnet test AIAnimalFind.slnx
dotnet format AIAnimalFind.slnx --verify-no-changes
```

Warnings are errors, package versions are centralised in `Directory.Packages.props` (an inline `Version` on a
`PackageReference` fails restore with NU1008), and style rules live in `.editorconfig`.

Every project has a committed `packages.lock.json`, and CI restores with `--locked-mode`. After you add or update a
package, run `dotnet restore AIAnimalFind.slnx --force-evaluate` and commit the changed lock files. All
`Microsoft.IdentityModel.*` packages are pinned to one version in `Directory.Packages.props`; keep them together.

## Configuration

Secrets are never committed. Locally they live in user-secrets; the non-secret settings are in
`src/Services/Auth/Auth.Api/appsettings*.json`.

| Key | Secret | Default | Meaning |
|---|---|---|---|
| `ConnectionStrings:AuthDb` | user-secret | none, required | Connection string of the Auth database |
| `Jwt:SigningKey:PrivateKeyPem` | **user-secret** | none, required | RSA private key (PKCS#8 PEM, at least 2048 bits) that signs access tokens |
| `Login:MinResponseDuration` | no | `00:00:00.300` (valid: 100 ms to 2 s) | Minimum time a login takes to answer (`200` or `401`), so the response time does not depend on the outcome |
| `Jwt:Issuer` | no | `https://localhost:7101` in `appsettings.Development.json`, otherwise required | `iss` claim |
| `Jwt:Audience`, `Jwt:AccessTokenLifetime`, `Jwt:ClockSkew` | no | `aianimalfind-api`, `00:15:00`, `00:01:00` | `aud` claim, access-token lifetime (1 to 60 minutes), validation clock skew |
| `Jwt:AdditionalPublicKeysPem` | no | empty | Public PEM keys that stay published while a key rotation is in progress |
| `RefreshTokens:Lifetime`, `RefreshTokens:MaxActiveSessionsPerUser` | no | `14.00:00:00`, `10` | Absolute session lifetime (at most 30 days) and active sessions per user |
| `Lockout:MaxFailedAttempts`, `Lockout:Duration` | no | `5`, `00:15:00` | Account lockout after consecutive failed logins |
| `RateLimiting:{Register,Login,Refresh}:{PermitLimit,Window,Segments}` | no | `10/1 h`, `20/1 min`, `30/1 min` (6 segments) | Per-IP limits; logout shares the `Refresh` limit |
| `Database:ApplyMigrationsOnStartup` | no | `false`; `true` in `appsettings.Development.json` | Apply EF Core migrations when the service starts |
| `ForwardedHeaders:KnownProxies`, `ForwardedHeaders:KnownIPNetworks` | no | empty | Proxies (IP or CIDR) whose `X-Forwarded-For`/`X-Forwarded-Proto` are trusted; with none configured only loopback proxies are trusted, so clients cannot spoof their IP |

If a required key is missing or invalid, start-up fails with a message that names the key (never a value).

### Database connection string

The development database is an Azure SQL database with Microsoft Entra-only authentication (no SQL passwords). The
value has this shape (replace the placeholder with the server name you were given):

```text
Server=tcp:<server-fqdn>,1433;Database=auth;Authentication=Active Directory Default;Encrypt=Strict;Connect Timeout=60;
```

```powershell
dotnet user-secrets set "ConnectionStrings:AuthDb" "<value>" --project src/Services/Auth/Auth.Api
az login --tenant <tenant-id>
$env:AZURE_TENANT_ID = "<tenant-id>"
```

### JWT signing key

Access tokens are signed with an RSA key that you generate once per developer machine. The key is never committed
(`*.pem`, `*.key`, `*.p12`, `*.pfx`, `secrets.json` and `.azure/` are git-ignored as a safety net) and must not be
printed or pasted anywhere. Generate it and store it straight in user-secrets (PowerShell 7):

```powershell
$pem = [System.Security.Cryptography.RSA]::Create(3072).ExportPkcs8PrivateKeyPem()
dotnet user-secrets set "Jwt:SigningKey:PrivateKeyPem" $pem --project src/Services/Auth/Auth.Api
Remove-Variable pem
```

Alternative with OpenSSL (write the file outside the repository, store it, then delete it):

```bash
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out "$HOME/auth-signing-key.pem"
dotnet user-secrets set "Jwt:SigningKey:PrivateKeyPem" "$(cat "$HOME/auth-signing-key.pem")" --project src/Services/Auth/Auth.Api
rm "$HOME/auth-signing-key.pem"
```

The key must stay stable: a new key invalidates every issued access token (refresh tokens are not affected). To rotate
without breaking sessions: (1) put the **public** PEM of the new key in `Jwt:AdditionalPublicKeysPem:0`, restart, wait
at least 5 minutes (the JWKS cache time); (2) make the new key the signing key and move the old public PEM into
`Jwt:AdditionalPublicKeysPem`, restart; (3) after at least 16 minutes remove the old public PEM. In an emergency
replace the key at once: all access tokens die within 15 minutes and clients refresh.

## Run Auth.Api locally

Set the two secrets above, sign in with the Azure identity that administers the database, then start the service:

```powershell
dotnet run --project src/Services/Auth/Auth.Api --launch-profile https
```

In `Development` the service applies pending EF Core migrations when it starts (`Database:ApplyMigrationsOnStartup`),
so a first start against an empty database creates the schema and seeds the roles `User`, `Moderator` and `Admin`.
The migration history table is `auth.__EFMigrationsHistory`. Rolling back to `0` (`dotnet ef database update 0`) drops all tables but leaves the empty `auth` schema, because the history table that records the rollback still lives in it. To apply migrations by hand instead:

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"   # so that user-secrets are read
dotnet tool restore
dotnet ef database update -p src/Services/Auth/Auth.Infrastructure -s src/Services/Auth/Auth.Api
```

Logs are written to the console as JSON with UTC timestamps. Auth events (registration, login success/failure,
lockout, refresh, refresh reuse, logout) are structured entries in the category `AIAnimalFind.Auth.Audit` with a user
id, a masked email (`a***@example.com`) and the client IP, never a password, token or key.

| URL | Purpose |
|---|---|
| `https://localhost:7101/health` | Readiness: `200 Healthy` when the database is reachable, `503 Unhealthy` otherwise (status text only) |
| `https://localhost:7101/alive` | Liveness: always `200 Healthy` while the process runs |
| `https://localhost:7101/scalar` | Scalar API reference (**Development only**) |
| `https://localhost:7101/openapi/v1.json` | OpenAPI 3.0 document (**Development only**) |

In every other environment the OpenAPI document and Scalar are not mapped and return `404`.

### API

| Method and route | Authorization | Success | Errors |
|---|---|---|---|
| `POST /api/auth/register` | anonymous, 10 requests/hour/IP | `201` `{ id, email, roles, createdAt }` (no token) | `400` field errors, `409` email taken, `413`, `415`, `429` |
| `POST /api/auth/login` | anonymous, 20/min/IP | `200` `{ access_token, token_type, expires_in, refresh_token, refresh_token_expires_in }` | `400`, `401` "Invalid email or password.", `413`, `415`, `429` |
| `POST /api/auth/refresh` | anonymous (the refresh token is the credential), 30/min/IP | `200` same body as login | `400`, `401` "Invalid refresh token.", `413`, `415`, `429` |
| `POST /api/auth/logout` | access token, 30/min/IP (shared with refresh) | `204` | `400`, `401`, `413`, `415`, `429` |
| `GET /api/auth/me` | access token | `200` `{ id, email, roles, createdAt }` | `401` |
| `GET /.well-known/jwks.json` | anonymous | `200` public keys, `Cache-Control: public, max-age=300` | - |

**Email rule.** The email is trimmed, normalised with Unicode NFKC and lower-cased; that normalised form is the account key
for registration, login and the duplicate check, so `ANNA@Example.com`, `anna@example.com` and the full-width spelling
`ａｎｎａ@example.com` are one account (this matches the database collation, which is case- and width-insensitive). Composed
and decomposed accents (`é`) are one spelling too. Rejected with `400` on `email`: more than 254 characters, whitespace,
control characters (category Cc), format characters such as zero-width space/joiner and bidirectional marks (Cf), other
separators, private-use or invalid UTF-16 text, an IP-literal domain (`a@[127.0.0.1]`, `a@127.0.0.1`), quoted local parts and
display names. Letters of any script and internationalised domains are accepted.

Errors are RFC 9457 `application/problem+json` with a `traceId` and, for a malformed body, a `detail` (malformed or non-object
JSON, a field of the wrong type with the field name but never the value, `413`, `415`). A login failure never says whether the email exists or
the account is locked. Five consecutive wrong passwords lock the account for 15 minutes.

### Try it from Scalar

1. Open `https://localhost:7101/scalar`. **Register** with `{ "email": "anna.k@example.com", "password": "Sunny-Meadow-42" }` (`201`).
2. **Log in** with the same body. Copy `access_token` and `refresh_token` from the response.
3. Open the Scalar authentication settings, choose *Bearer*, paste the access token. **Get my account** now returns your account.
4. **Exchange a refresh token** with the `refresh_token`. You get a new pair; the old refresh token is dead.
5. **Log out** (needs the access token) with the newest refresh token (`204`).

### Rules for clients of the refresh token

- A refresh token is single use. Always store the **newest** pair that a login or refresh returned.
- **Send refresh calls one at a time.** Using the same token twice (for example two tabs refreshing at once) looks like
  token theft: the whole session is revoked and the user has to log in again.
- The session ends 14 days after login regardless of activity; the refresh response shows the remaining time.
- Logout revokes the refresh token at once, but the access token that was already issued stays valid until it
  expires (at most 15 minutes).

### Security notes and accepted residual risks

- **Login timing.** Every login path performs exactly one password-hash verification and returns the identical `401`.
  The wrong-password path also writes the failure counter, which costs more database round trips than the unknown-email and
  locked paths, so every `200` and `401` is held until `Login:MinResponseDuration` (default 300 ms) has passed since the
  request reached the handler. The duration then no longer depends on the outcome; `400` validation errors are not padded.
  The floor must be above the slowest real login. A login that is slower anyway gets no extra delay and is logged (warning
  EventId 3103) and counted (`auth.login.floor_exceeded`): raise the setting if that repeats, for example with a database
  in another region or while a serverless database resumes. Each login holds a request thread-free (an async wait) for up to
  the floor, which is why logins are rate limited per IP. Registration still reveals whether an email exists (`409`,
  accepted while emails are unconfirmed) and is throttled to 10 requests per hour per IP.
- **Parallel guesses.** The failed-attempt budget of an account (5) is spent atomically *before* the password is
  verified: one conditional `UPDATE ... OUTPUT` on the user row (the row lock serialises parallel requests, also across
  instances) takes one attempt, and the attempt that uses the last one sets the lockout in the same statement. A request
  that is refused (locked, or the budget is already spent by parallel requests) gets the dummy hash and the generic `401`.
  A burst of parallel guesses therefore cannot verify more than 5 passwords per lockout window, and a correct password that
  arrives after the budget is spent gets `401`. A correct password resets the count; if another request locked the
  account first, it also answers `401`; because of this, 5 or more simultaneous correct logins on one account can partly get
  `401` (the budget is spent by whichever requests arrive first), by design. Exactly one lockout event (EventId 1103) is
  written per lockout. Both statements also change the account's `ConcurrencyStamp`, so an Identity update that loaded the
  account before them (for example a password change racing a login) fails with a concurrency error instead of writing its
  old lock fields back. If the connection drops after a reserve committed, the retry may spend a second attempt; that can
  only make the lockout stricter, never looser. Check M7b and M7c after any change to the login path.
- **Rate limits are per IP and per instance.** Without `ForwardedHeaders:*` the service sees the address of the connection;
  behind an ingress all clients would share one partition, so outside Development the service logs a start-up warning
  (EventId 3201) when no proxy is configured. Configure the proxy before hosting Auth behind one.
- **Retried transactions.** If the connection drops while a refresh rotation commits, the retry cannot tell its own
  committed consume from reuse. The session is then left alone (the request gets `401`, the client logs in again) instead
  of being revoked as theft.
### Serverless database notes

- The development database auto-pauses when idle. The first request after a pause can take up to about a minute
  while it resumes (the first start of Auth.Api waits for it); `/health` may report `503` until then. Connections retry automatically.
- The free monthly allowance is limited. Stop Auth.Api and close SQL tools when you are done, so the database can pause.

## Testing

**Policy: unit tests only.** The suite (`tests/Auth.UnitTests`, xUnit v3, Shouldly, Moq) runs without Docker, a
database, Azure or user-secrets. There are no integration or end-to-end tests. Logic is tested through its seams:
handlers are called as methods, ASP.NET Identity runs for real over an in-memory store, the refresh-token rules run over
a mocked or in-memory repository, and endpoint wiring (authorization, rate-limit policy, status codes, filters) and the
generated OpenAPI 3.0 document are asserted on a host that is built but never started. Every acceptance test carries
`[Trait("AC", "US-n/Sk")]`, and a test keeps those tags consistent with the story.

What unit tests cannot show (real SQL, the unique index, atomic token consumption, Identity lockout against the real
store, the rate limiter and authentication middleware over HTTP, TLS/HSTS, Scalar in a browser) is verified by the manual
checklist below. Run it against the Azure SQL development database after any change that touches persistence, hosting
or security, and record the result (never paste tokens or keys into a report).

### Manual verification checklist

Start the service (`dotnet run --project src/Services/Auth/Auth.Api --launch-profile https`) and use PowerShell 7.3+:

```powershell
$base = "https://localhost:7101"
# Example: log in. Bodies are single-quoted JSON; add -H "Authorization: Bearer $token" for protected endpoints.
curl.exe -s -i -k --json '{"email":"anna.k@example.com","password":"Sunny-Meadow-42"}' "$base/api/auth/login"
```

A "Production run" means: `$env:ASPNETCORE_ENVIRONMENT = "Production"; dotnet run --project src/Services/Auth/Auth.Api --no-launch-profile`
with the settings passed as process environment variables of that shell only (user-secrets are not read in Production):
`$env:ConnectionStrings__AuthDb`, `$env:Jwt__Issuer`, `$env:Jwt__SigningKey__PrivateKeyPem` (read the key from a file outside the
repository). The in-memory rate limiter is per process, so **restart the service before M6**; registration allows only
10 requests per hour per IP.

| ID | Check | Steps | Expected |
|---|---|---|---|
| M1 | Healthy against the dev DB | Start (Development, DB awake); `curl.exe -s -i -k $base/health` and `/alive` | `200` body `Healthy` within 30 s of the start (the first start after a pause takes about a minute); `/alive` `200`; JSON log lines in the console |
| M2 | Unhealthy DB and Production hardening | Production run with `Server=tcp:127.0.0.1,1;Database=auth;Connect Timeout=2;Encrypt=false` as the connection string; request `/health`, `/alive`, `/openapi/v1.json`, `/scalar`, `/does-not-exist`; for HSTS `curl.exe -s -i -k --resolve auth.test:7101:127.0.0.1 https://auth.test:7101/alive` | `/health` `503` body exactly `Unhealthy`; `/alive` `200`; docs `404`; `404` is `application/problem+json` with `traceId` and no stack trace; `Strict-Transport-Security` present for `auth.test`; **no `Server` header**; the console log has a warning with the connection failure (not in the response) |
| M3 | OpenAPI document and Scalar | Development; open `$base/openapi/v1.json`; open `$base/scalar` with the browser console open | `openapi` starts with `3.0`; title `Auth.Api`; exactly the 6 API paths (none of `/health`, `/alive`, `/openapi`, `/scalar`); every operation has summary, description, request example (where there is a body), response example and error codes; `security` only on `logout` and `me`; no private key material; Scalar renders with no console errors |
| M4 | Missing configuration | Production run without `Jwt__SigningKey__PrivateKeyPem`, then without `ConnectionStrings__AuthDb` | The process exits non-zero; the message names the missing key; no secret value is printed |
| M5 | Migrations, schema, seed, restart, rollback, hash storage | Empty database; start in Development. Query with Azure Data Studio or any SQL client signed in with Entra: `SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID('auth')`, `SELECT Name FROM auth.Roles`, `SELECT name, is_unique, has_filter, filter_definition FROM sys.indexes WHERE object_id = OBJECT_ID('auth.Users')`, `SELECT name FROM sys.columns WHERE object_id = OBJECT_ID('auth.Users') AND name LIKE 'Phone%'`, `SELECT MigrationId FROM auth.__EFMigrationsHistory`. Restart and re-run the roles query. After a login: `SELECT TOP 3 DATALENGTH(TokenHash) FROM auth.RefreshTokens`. Stop the service; `dotnet ef database update 0 ...`, then `dotnet ef database update ...` (with `ASPNETCORE_ENVIRONMENT=Development`) | Tables `Users, Roles, UserRoles, UserClaims, UserLogins, UserTokens, RoleClaims, RefreshSessions, RefreshTokens` plus the history table, all in schema `auth`; exactly `User`, `Moderator`, `Admin` (still 3 after the restart); unique filtered index `UX_Users_NormalizedEmail`; no phone columns; one migration row; token hashes are 32 bytes and there is no plain-token column; rollback to 0 and re-apply both succeed |
| M6 | Rate limits over HTTP | Restart first. Register 11 times with an invalid body (for example `{"email":"x","password":"y"}`), login 21 times with a body that lacks the password, refresh 31 times with `{"refreshToken":"x"}` (logout counts toward the refresh limit) | The 11th register, the 21st login and the 31st refresh call return `429` with `Retry-After` and a problem body; the first calls return `400`, `400` and `401` |
| M7 | Lockout end to end | Register `lock-1@example.com`; five logins with a wrong password; then the correct password; then `UPDATE auth.Users SET LockoutEnd = DATEADD(minute, -1, SYSDATETIMEOFFSET()) WHERE NormalizedEmail = 'LOCK-1@EXAMPLE.COM'` (or wait 15 minutes) and log in again; meanwhile log in as another user | The correct password while locked returns `401` with the same body as a wrong password; after the lockout ended `200`; the other user gets `200` |
| M7b | Parallel wrong passwords lock the account | Register `lock-2@example.com`; send 10 wrong-password logins at the same time (`1..10 \| ForEach-Object -Parallel { curl.exe -s -o NUL -w "%{http_code}\n" -k --json '{"email":"lock-2@example.com","password":"Not-The-Password-1"}' "$using:base/api/auth/login" }`); then log in with the correct password; query `SELECT AccessFailedCount, LockoutEnd FROM auth.Users WHERE NormalizedEmail = 'LOCK-2@EXAMPLE.COM'` | All 10 calls return `401`; the correct password now returns `401` (identical body); `LockoutEnd` is set (the budget was spent before any password was verified, so no guess was lost to concurrent updates) |
| M7c | Parallel guesses cannot reach a correct password | Register `lock-3@example.com`; send 19 wrong-password logins and, after they were sent, 1 correct login, all at the same time (for example 19 + 1 requests in one `ForEach-Object -Parallel` with `-ThrottleLimit 20`, the correct password on the last index); then log in with the correct password again; count the console lines with EventId 1103 for that email | No `200` and no `500` in the burst (all `401`); the correct password right afterwards is `401` until the lockout ends; exactly one EventId 1103 line |
| M8 | Authentication pipeline | `GET /api/auth/me` without a header; with a token whose last characters were changed; with a token whose payload was edited; with an expired token (wait 16 minutes after a login); `POST /api/auth/logout` without a token; `GET /api/auth/me` with a valid token | `401` with the bare `WWW-Authenticate: Bearer` (no `error`/`error_description`: the reason is not disclosed) for no/invalid/expired tokens (problem body when no token is sent); logout without a token is `401` and the refresh token still works afterwards; a valid token gives `200` with `Cache-Control: no-store` |
| M9 | Refresh rotation, reuse, concurrency, logout | Log in (R1); refresh with R1 (R2); refresh with R1 again; refresh with R2. Log in again (R3) and send two refresh calls with R3 in parallel (`1..2 \| ForEach-Object -Parallel { ... }`). Log in (R5), log out with R5 and its access token, refresh with R5 | R1 reuse `401` and then R2 `401` (the chain is revoked; the console shows the warning event 1203); the parallel pair gives exactly one `200` and one `401`; after logout `204`, R5 refresh `401` |
| M10 | Request format and size | Register with `Content-Type: text/plain`; with `{not json`; with no body; with a 9 KB body (also chunked: `Transfer-Encoding: chunked`) | `415`, `400`, `400`, `413` (and `413` for the chunked body), all `application/problem+json` |
| M11 | Duplicate-registration race | Send 4 parallel registrations of one new email | Exactly one `201`, the others `409`; one row in `auth.Users` |
| M11b | Duplicate email, different case and spelling (sequential) | `$h = '{"email":"qa-dup@example.com","password":"Sunny-Meadow-42"}'`; register it (`201`); register `{"email":"QA-DUP@Example.COM", ...}`; register the full-width spelling `{"email":"ｑａ-ｄｕｐ@example.com", ...}`; query `SELECT COUNT(*) FROM auth.Users WHERE NormalizedEmail = 'QA-DUP@EXAMPLE.COM'` | First `201` with body `{ id, email: "qa-dup@example.com", roles: ["User"], createdAt }`; the second and third `409` with `application/problem+json` (`type` ends in `/problems/email-taken`, `detail` "An account with this email already exists."); the count is `1`; logging in with any of the three spellings reaches the same account |
| M12 | Logs contain no secrets | Redirect the console of M5-M11 to a file outside the repository; search it **case-insensitively** (`Select-String -CaseSensitive:$false`) for the test passwords, `eyJ`, `PRIVATE KEY`, a refresh token you used, and every email address you registered (the database may print them in upper case); delete the file afterwards | No matches; audit lines show the masked email, the user id and the client IP; EF parameter values appear as `?` |
| M17 | Full round trip register, login, me, refresh, logout | Register `rt@example.com` (`$r`); login (`$t`); `GET /api/auth/me` with `Authorization: Bearer <access_token>`; `POST /api/auth/refresh` with `{"refreshToken":"<refresh_token>"}`; `POST /api/auth/logout` with the **new** access token and `{"refreshToken":"<new refresh_token>"}`; `POST /api/auth/refresh` with that refresh token again; `GET /api/auth/me` with the access token again | Register `201` `{ id, email, roles: ["User"], createdAt }`, `Cache-Control: no-store`, no token; login `200` `{ access_token, token_type: "Bearer", expires_in: 900, refresh_token, refresh_token_expires_in }` (about 1209600), `Cache-Control: no-store`, taking at least 300 ms; me `200` `{ id, email: "rt@example.com", roles: ["User"], createdAt }` with the same `id` as the registration; refresh `200` same shape as login with both tokens different; logout `204` with no body; refresh with the logged-out token `401` `{ ..., "detail": "Invalid refresh token." }`; me `200` until the access token expires (at most 15 minutes) |
| M18 | Login timing floor | Register `tm-1@example.com`; send at least 12 logins each for (a) an unknown email, (b) `tm-1@example.com` with a wrong password (stay below 5 so the account is not locked: use 4, then repeat with fresh users `tm-2`, `tm-3`), (c) a locked account; time them (`Measure-Command { curl.exe ... }`); look for the 3103 warning in the console | The medians of the three outcomes differ by about 10 ms or less and all are at least 300 ms; no warning 3103 (if there is one, raise `Login:MinResponseDuration`) |
| M13 | Response headers | Inspect `/alive`, a login response and `/api/auth/me` | `X-Content-Type-Options`, `Referrer-Policy`, `X-Frame-Options` and the CSP on every response; `Cache-Control: no-store` on login, refresh and `me` |
| M14 | JWKS | `curl.exe -s -i -k $base/.well-known/jwks.json`; decode the header of a fresh access token in an offline tool | `200` anonymous, `Cache-Control: public, max-age=300`, keys with `kty, use, alg, kid, n, e` only, and the token's `kid` is listed |
| M15 | Restart keeps tokens valid | Log in; restart the service; `GET /api/auth/me` with the old access token (within 15 minutes) and refresh with the old refresh token | `200` and `200` |
| M16 | Repository, build and CI rules | `git grep -n -I -E "Password=\|AccountKey=\|SharedAccessKey\|eyJ[A-Za-z0-9_-]{10,}\."` and `git grep -n -I -E "MII[A-Za-z0-9+/]{40,}"`; `git ls-files` shows no key or secrets files; add `string s = null;` to a source file and build; add `Version="1.0.0"` to a `PackageReference` and restore; make one test fail; push a throw-away branch with a formatting error, a warning or a failing test and open a draft PR; in Azure DevOps check the policies of `main` | No hits; no key files tracked; the build fails with `CS8600`; restore fails with `NU1008`; `dotnet test` exits non-zero; the pipeline fails at the matching step; `main` requires a pull request and the build validation |

## Continuous integration

`azure-pipelines.yml` runs on pushes to `main` and, through the branch-policy build validation, on every pull request
to `main`: restore in locked mode (`packages.lock.json` must be current), build with `-warnaserror`,
`dotnet format --verify-no-changes`, unit tests (results and coverage published) and a vulnerable-package check
(`tools/ci/check-vulnerable-packages.ps1`, which reads the JSON output of `dotnet list package` and fails on any
vulnerability, any reported problem or unreadable output). It runs on the Microsoft-hosted `ubuntu-latest` pool. The
pipeline needs no service connection, secret or Azure resource.

## Branch policy on `main`

`main` is protected by a branch policy configured in Azure DevOps (not in this repository): changes arrive only
through a pull request, and the CI pipeline above is a required build. Never push to `main` directly.
