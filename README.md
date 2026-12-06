# AIAnimalFind

AI-powered platform for lost and found pets. Users publish lost and found listings; an AI service matches them.

| Part | Project | What it does |
|---|---|---|
| Auth service | `src/Services/Auth` | Accounts with e-mail and password or Google, JWT access tokens, rotating refresh tokens, roles, a public key set (JWKS). Database `auth` |
| Main service | `src/Services/Main` | Listings with photos and location, search, reports, moderation, contact requests. Database `main` |
| AiAnalysis service | `src/Services/AiAnalysis` | Azure Functions: reads the listing state documents of Main, describes the photos, stores embeddings. Database `ai` |
| API gateway | `src/Gateway/Gateway.Api` | The single entry point of Web to Auth and Main: routing, authorization, rate limiting, resilience. See [API gateway](#api-gateway) |
| Web | `src/Web/AIAnimalFind.Web` | The Blazor web app (a backend for frontend). Architecture, user flows, technology choices and tests: [frontend/](frontend/README.md). See [Running Web locally](#running-web-locally) |

The architecture, the reasons for the split into services and the deployment are in [architecture/](architecture/README.md),
with two diagrams. The API documentation is in [contracts/](contracts/README.md): a
[Getting Started guide](contracts/getting-started.md), a [step-by-step tutorial](contracts/tutorial-first-listing.md), the
validated OpenAPI 3.0 and AsyncAPI 3.0 files and an offline API reference (Redoc). The database package is in [db/](db/README.md). The back end (framework, layers and SOLID, error handling, logging, deployment status, code coverage) is described in
[backend/](backend/README.md); `pwsh tools/coverage.ps1` produces the coverage report.

## Prerequisites

- .NET SDK `10.0.403` or a later patch of the `10.0.4xx` band (`global.json`, `rollForward: latestPatch`).
- Azure CLI (`az`), signed in (`az login --tenant <tenant-id>`) - required for **every** local run of Auth.Api: it reads the
  secrets (the JWT signing key and the other secrets) from Azure Key Vault with your identity. It is **not** used for the Auth
  database: locally Auth runs on SQL Server LocalDB (next item).
- SQL Server **LocalDB** (installed with Visual Studio, or from the SQL Server Express LocalDB installer; check with
  `sqllocaldb info`) - the database of a local Auth.Api. Without it Auth.Api stops at start with a SQL connection error.
- Access to the development vault `kv-aianimalfind-dev-sdc2`: the owner has the role `Key Vault Secrets Officer`; anyone who
  only runs the service needs at least `Key Vault Secrets User`. The vault is reachable from all networks and protected by
  Microsoft Entra ID and RBAC only (no IP firewall); every read and write is audited (`AuditEvent` in Log Analytics).
- PowerShell 7.3 or newer for the copy-paste commands below (`curl.exe` ships with Windows).
- No Docker is needed: the test suite consists of unit tests (see [Testing](#testing)), plus two browser tests of Web that run
  only on demand against a running system and are skipped otherwise ([tests/AIAnimalFind.Web.E2ETests](tests/AIAnimalFind.Web.E2ETests/README.md)).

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

Secrets live only in Azure Key Vault (ADR-0007, ADR-0008), locally and in Azure; they are never committed and never
stored in user-secrets, environment variables or appsettings files. The service reads the vault named by `KeyVault:Uri`
with your `az login` (in Azure: with its managed identity). The non-secret settings are in
`src/Services/Auth/Auth.Api/appsettings*.json`.

| Key | Secret | Default | Meaning |
|---|---|---|---|
| `KeyVault:Uri` | no | `https://kv-aianimalfind-dev-sdc2.vault.azure.net/` in `appsettings.Development.json`, otherwise the environment variable `KeyVault__Uri`; required in every environment | The vault that holds the secrets (https, host `*.vault.azure.net`, no path) |
| `ConnectionStrings:AuthDb` | **Key Vault** (`ConnectionStrings--AuthDb`) | none, required | Connection string of the Auth database |
| `Jwt:SigningKey:PrivateKeyPem` | **Key Vault** (`Jwt--SigningKey--PrivateKeyPem`) | none, required | RSA private key (PKCS#8 PEM, `PRIVATE KEY` block, RSA, at least 2048 bits; PKCS#1 and encrypted keys are rejected) that signs access tokens |
| `Login:MinResponseDuration` | no | `00:00:00.300` (valid: 100 ms to 2 s) | Minimum time a login takes to answer (`200` or `401`), so the response time does not depend on the outcome |
| `Jwt:Issuer` | no | `https://localhost:7101` in `appsettings.Development.json`, otherwise required | `iss` claim |
| `Jwt:Audience`, `Jwt:AccessTokenLifetime`, `Jwt:ClockSkew` | no | `aianimalfind-api`, `00:15:00`, `00:01:00` | `aud` claim, access-token lifetime (1 to 60 minutes), validation clock skew |
| `Jwt:AdditionalPublicKeysPem` | no | empty | Public PEM keys that stay published while a key rotation is in progress |
| `RefreshTokens:Lifetime`, `RefreshTokens:MaxActiveSessionsPerUser` | no | `14.00:00:00`, `10` | Absolute session lifetime (at most 30 days) and active sessions per user |
| `Lockout:MaxFailedAttempts`, `Lockout:Duration` | no | `5`, `00:15:00` | Account lockout after consecutive failed logins |
| `RateLimiting:{Register,Login,Refresh}:{PermitLimit,Window,Segments}` | no | `10/1 h`, `20/1 min`, `30/1 min` (6 segments) | Per-IP limits; logout shares the `Refresh` limit |
| `RateLimiting:RoleManagement:{PermitLimit,Window,Segments}` | no | `30/1 min` (6 segments) | Limit of the role management endpoints, per authenticated caller (the `sub` of the access token), per client IP when there is no valid token |
| `RateLimiting:AccountDeletion:{PermitLimit,Window,Segments}`, `RateLimiting:AccountDeletionInfo:{...}` | no | `10/15 min`, `60/15 min` (6 segments) | Limit of `POST /api/auth/me/deletion` and, separately, of the `GET` that the page reads on every load and submit (so reading never uses up the delete budget), per authenticated caller; wrong passwords are limited separately by the login attempt budget |
| `Erasure:MainBaseUrl`, `Erasure:ServiceTokenAudience` | no | `https://localhost:7301`, `aianimalfind-main-internal` in `appsettings.Development.json`, otherwise required | Where Auth calls Main to erase a deleted account (absolute https; `http` only for localhost in Development) and the single `aud` of the service token (must differ from `Jwt:Audience`; Main's `Jwt:InternalAudience` must equal it) |
| `Erasure:ServiceTokenSubject`, `Erasure:ServiceTokenLifetime`, `Erasure:MainCallTimeout` | no | `service:auth`, `00:01:00` (30 s to 5 min), `00:00:10` (2 to 30 s) | The `sub` of the service token (Main's `Jwt:InternalCaller`), its lifetime, and how long the inline call to Main may take |
| `Erasure:RetryBackoff`, `Erasure:WarnAfter`, `Erasure:ErrorAfter` | no | `1, 5, 30 min, 2 h, 6 h, 12 h` (the last step repeats), `7.00:00:00`, `25.00:00:00` | Retry of a pending call to Main (never gives up); log level rises to warning / error by the age of the oldest pending erasure (error must stay below 30 days) |
| `RoleManagement:BootstrapAdminEmail` | no, but **personal data**: never committed | empty (bootstrap off) | Email of the owner who becomes the first Admin, see "First Admin (bootstrap)". **Environment variable or command line only**: a configuration file that holds the key stops the start |
| `Database:ApplyMigrationsOnStartup` | no | `false`; `true` in `appsettings.Development.json` | Apply EF Core migrations when the service starts |
| `ForwardedHeaders:KnownProxies`, `ForwardedHeaders:KnownIPNetworks` | no | empty | Proxies (IP or CIDR) whose `X-Forwarded-For`/`X-Forwarded-Proto` are trusted; with none configured only loopback proxies are trusted, so clients cannot spoof their IP |

If a required key is missing or invalid, start-up fails with a message that names the key (never a value).

**Key Vault rules.**

- A secret name is the configuration key with `:` replaced by `--` (`Jwt:SigningKey:PrivateKeyPem` is the secret
  `Jwt--SigningKey--PrivateKeyPem`). Only the two secrets in the table are loaded, and only when they are enabled and
  inside their validity window; any other secret in the vault is ignored.
- The vault is the **only** source of these two keys. If one of them is also set by an environment variable, the command
  line or an appsettings file, the service stops and names the key and the kind of source (never the value). There is no
  fallback and no override.
- The secrets are read once at start-up; rotating a secret takes a restart. A running instance does not need the vault.
- The credential chain is fixed in code: the Azure CLI login, and outside Development also the managed identity. No
  `AZURE_CLIENT_SECRET` and no `AZURE_TOKEN_CREDENTIALS` is needed, and neither has any effect on the vault credential.
- Start-up failures (missing or invalid `KeyVault:Uri`, no `az login`, access denied, vault unreachable, a secret that is
  missing, disabled or expired) end the process with the line `Auth.Api start-up failed: ...` on standard error and exit
  code 1; no HTTP request is served. For a secret that is missing or invalid, the host may log the same value-free
  validation failure ("Hosting failed to start") as JSON first; neither text contains a value.
- `dotnet ef` does **not** build the host and does not read the vault: a design-time factory (`DesignTimeAuthDbContextFactory`) gives it the context with a placeholder connection string that is never opened. `dotnet ef migrations add` (and `remove`, `dbcontext info`) therefore need no `az login`, no vault and no network. Commands that connect (`database update`) need the real connection string, see "Run Auth.Api locally".

### Database connection string

The secret `ConnectionStrings--AuthDb` in the vault is the connection string of the **hosted** Auth database (Azure SQL with
Microsoft Entra-only authentication, no SQL passwords; hosted in Azure it signs in with the managed identity). The value has this
shape (replace the placeholder with the server name you were given):

```text
Server=tcp:<server-fqdn>,1433;Database=auth;Authentication=Active Directory Managed Identity;Encrypt=Strict;Connect Timeout=60;
```

The owner of the vault stores it as the secret `ConnectionStrings--AuthDb` (one line, no credential in it, so `--output none`
is not strictly needed but keeps the terminal quiet):

```powershell
az keyvault secret set --vault-name kv-aianimalfind-dev-sdc2 --name ConnectionStrings--AuthDb --value "<value>" --output none
```

**Locally the vault value is not used for the database** (ADR-0032). In Development the service takes the connection string from
the non-secret setting `Database:DevelopmentConnectionString` in `src/Services/Auth/Auth.Api/appsettings.Development.json`: a
SQL Server LocalDB string with integrated security and no user id or password
(`Server=(localdb)\MSSQLLocalDB;Database=aaf_auth_local;Integrated Security=true;TrustServerCertificate=true`). When the setting is present
in Development it wins over the vault value; outside Development the setting must not exist at all (the service refuses to
start if it does), and a value with a user id or a password is refused everywhere. Nothing with a credential is ever stored in a
file. The file is not part of the published image. The vault is still read for the other secrets, so you still need `az login`:

```powershell
az login --tenant <tenant-id>
$env:AZURE_TENANT_ID = "<tenant-id>"
```

### JWT signing key

Access tokens are signed with an RSA private key that lives only in the Key Vault secret `Jwt--SigningKey--PrivateKeyPem`
(content type `application/x-pem-file`). **Only the vault owner (a human) generates or replaces it.** Never paste or print
the key, never run these commands inside an AI or agent session, and do not use `Start-Transcript` or `-Verbose`: the key
must not reach a file, a command-line argument, the shell history or the terminal. (`*.pem`, `*.key`, `*.p12`, `*.pfx`,
`secrets.json` and `.azure/` are git-ignored as a safety net.)

**A. Generate a new key straight into the vault (Windows, PowerShell 7).** The key exists only in memory and in the HTTPS
request body; only the new version id is printed:

```powershell
$vault = "kv-aianimalfind-dev-sdc2"
$name  = "Jwt--SigningKey--PrivateKeyPem"
$token = az account get-access-token --resource https://vault.azure.net --query accessToken --output tsv
$rsa   = [System.Security.Cryptography.RSA]::Create(3072)
$body  = @{ value = $rsa.ExportPkcs8PrivateKeyPem(); contentType = "application/x-pem-file" } | ConvertTo-Json -Compress
$rsa.Dispose()
$result = Invoke-RestMethod -Method Put -Uri "https://$vault.vault.azure.net/secrets/${name}?api-version=7.5" `
  -Headers @{ Authorization = "Bearer $token" } -ContentType "application/json" -Body $body
"Stored version: " + ($result.id -split '/')[-1]     # prints only the version id
Remove-Variable token, body, result
```

Why not `az keyvault secret set --value $pem`: the value would be a process argument (visible in the process list), a
multi-line argument is mangled by `az.cmd` on Windows, and `--file` needs a key file on disk.

**B. Linux, macOS or WSL (pipe, nothing on disk).** `--output none` is mandatory (the default output prints the value):

```bash
set -o pipefail
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 \
  | az keyvault secret set --vault-name kv-aianimalfind-dev-sdc2 --name Jwt--SigningKey--PrivateKeyPem \
      --file /dev/stdin --encoding utf-8 --content-type application/x-pem-file --output none
```

If the installed `az` cannot read `/dev/stdin`, use variant A.

The vault has purge protection: **never delete the secret** to "reset" it; set a new version instead. A new key
invalidates every access token that was signed with the old one (refresh tokens are not affected); clients refresh and
get tokens of the new key.

**Planned rotation without breaking sessions** (human only, in your own terminal, never in an agent session):

1. Derive the **public** PEM of the current key from the vault secret and publish it in the non-secret setting
   `Jwt:AdditionalPublicKeysPem` (here as the environment variable `Jwt__AdditionalPublicKeysPem__0` of the shell that
   starts Auth). The private key is read into memory only; only the public key is kept.

   Linux, macOS or WSL:

   ```bash
   export Jwt__AdditionalPublicKeysPem__0="$(az keyvault secret show --vault-name kv-aianimalfind-dev-sdc2 --name Jwt--SigningKey--PrivateKeyPem --query value --output tsv | openssl pkey -pubout)"
   ```

   PowerShell 7 (no file; nothing but the public key is stored):

   ```powershell
   $token  = az account get-access-token --resource https://vault.azure.net --query accessToken --output tsv
   $secret = Invoke-RestMethod -Uri "https://kv-aianimalfind-dev-sdc2.vault.azure.net/secrets/Jwt--SigningKey--PrivateKeyPem?api-version=7.5" `
     -Headers @{ Authorization = "Bearer $token" }
   $rsa = [System.Security.Cryptography.RSA]::Create()
   $rsa.ImportFromPem($secret.value)
   $env:Jwt__AdditionalPublicKeysPem__0 = $rsa.ExportSubjectPublicKeyInfoPem()
   $rsa.Dispose(); Remove-Variable token, secret, rsa
   ```

2. Run variant A (or B) to store the new key, then restart Auth from the same shell. New tokens are signed with the new
   key; tokens of the old key still validate and the JWKS lists both keys.
3. After at least 16 minutes (access-token lifetime plus clock skew) remove the variable (`Remove-Item Env:Jwt__AdditionalPublicKeysPem__0`,
   or `unset Jwt__AdditionalPublicKeysPem__0`) and restart Auth.
4. Disable the previous secret version. Find its id with a metadata-only listing (no values); the older `created` date is
   the old version:

   ```powershell
   az keyvault secret list-versions --vault-name kv-aianimalfind-dev-sdc2 --name Jwt--SigningKey--PrivateKeyPem `
     --query "[].{id:id, enabled:attributes.enabled, created:attributes.created}" --output table
   az keyvault secret set-attributes --id <old version id> --enabled false
   ```

Today only Auth validates its own tokens, so the new key can sign at once. Once other services validate through the cached
JWKS (`Cache-Control: max-age=300`), they may reject a token with a new `kid` for up to 5 minutes after the switch; the
feature that adds such a service must extend this procedure: publish the new public key in `Jwt:AdditionalPublicKeysPem`
first and wait 5 minutes before the new key becomes the signing key.

**Emergency rotation** (the key is compromised) = A, then restart: all access tokens die at once, clients refresh.

## Run Auth.Api locally

Make sure the two secrets exist in the vault (owner: see above), SQL Server LocalDB is installed, and sign in with the Azure
identity that has access to the vault (`az login --tenant <tenant-id>`; the database is local, so no Azure database rights are
needed), then start the service:

```powershell
az login --tenant <tenant-id>
$env:AZURE_TENANT_ID = "<tenant-id>"
dotnet run --project src/Services/Auth/Auth.Api --launch-profile https
```

On start the console shows one line (EventId 2201) such as `Loaded 2 secrets from Azure Key Vault
kv-aianimalfind-dev-sdc2.vault.azure.net: Jwt:SigningKey:PrivateKeyPem, ConnectionStrings:AuthDb` - key names only,
never values - and one line (EventId 2202) that says the connection comes from `Database:DevelopmentConnectionString` instead of
the vault value (the key name only, never the connection string).

In `Development` the service applies pending EF Core migrations when it starts (`Database:ApplyMigrationsOnStartup`),
so a first start against an empty LocalDB database (`aaf_auth_local`, created on first use) creates the schema and seeds the roles `User`, `Moderator` and `Admin`.
The migration history table is `auth.__EFMigrationsHistory`. Rolling back to `0` (`dotnet ef database update 0`) drops all tables but leaves the empty `auth` schema, because the history table that records the rollback still lives in it. To apply migrations by hand instead, pass the connection string explicitly: the design-time factory only knows a placeholder.
For your local database use the LocalDB string (`Server=(localdb)\MSSQLLocalDB;Database=aaf_auth_local;Integrated Security=true;TrustServerCertificate=true`);
for the Azure SQL development database the string has `Authentication=Active Directory Default` (Microsoft Entra sign-in, no
password; get it from the vault owner, keep it in your shell only, never in a file, and run `az login` first so that the SQL
driver can get the Entra token). Or simply start the service in Development, which applies the migrations to LocalDB itself.

```powershell
dotnet tool restore
dotnet ef database update -p src/Services/Auth/Auth.Infrastructure -s src/Services/Auth/Auth.Api --connection "<connection string>"
```

Logs are written to the console as JSON with UTC timestamps. Auth events (registration, login success/failure,
lockout, refresh, refresh reuse, logout, Google sign-in: EventIds 1401 to 1404) are structured entries in the category `AIAnimalFind.Auth.Audit` with a user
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
| `POST /api/auth/google` (only when Google sign-in is enabled, see "Google sign-in") | anonymous (the Google ID token is the credential), 20/min/IP | `200` same body as login | `400`, `401` "Google sign-in failed." / "Your Google email address is not verified.", `409`, `413`, `415`, `429`, `503` + `Retry-After: 30` |
| `POST /api/auth/refresh` | anonymous (the refresh token is the credential), 30/min/IP | `200` same body as login | `400`, `401` "Invalid refresh token.", `413`, `415`, `429` |
| `POST /api/auth/logout` | access token, 30/min/IP (shared with refresh) | `204` | `400`, `401`, `413`, `415`, `429` |
| `GET /api/auth/me` | access token | `200` `{ id, email, roles, createdAt }` | `401` |
| `GET /.well-known/jwks.json` | anonymous | `200` public keys, `Cache-Control: public, max-age=300` | - |
| `GET /api/auth/users?email=&role=&page=&pageSize=` | access token of an **Admin** (checked against the database), 30/min per caller | `200` `{ items: [{ id, email, roles, staffEligibility, signInMethods, createdAt }], page, pageSize, total }` | `400` field errors, `401`, `403`, `429` |
| `POST /api/auth/users/{userId}/roles` body `{ "role": "Moderator" }` | **Admin**, 30/min per caller | `200` `{ id, roles }` (also when already held) | `400` field `role`, `401`, `403`, `404` "User not found.", `409`, `413`, `415`, `429` |
| `DELETE /api/auth/users/{userId}/roles/{role}` | **Admin**, 30/min per caller | `200` `{ id, roles }` (also when not held) | `400`, `401`, `403`, `404`, `409` "The last Admin cannot be removed.", `429` |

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

(The same rules apply to the token pair that `POST /api/auth/google` returns.)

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

## Google sign-in

Users can sign in with their Google account instead of a password. The client (a web page or an app) uses Google Identity
Services, gets a Google **ID token** and posts it to `POST /api/auth/google`; Auth checks it offline against Google's
published keys and answers with the **same token pair as the password login** (access token 15 minutes, refresh token
14 days, `Cache-Control: no-store`). Refresh, logout and `GET /api/auth/me` work exactly as for a password session.

**There is no Google client secret anywhere in this system.** The ID-token flow does not need one: nothing about Google goes
into Key Vault, the allow-list of the two vault secrets does not change, and the only Google value is the public client ID.
Do not copy a client secret into a file, the vault, a chat or a ticket; if the Google console shows one, leave it alone.

### Google Cloud setup (once, by the owner; no values go into the repository)

1. In the Google Cloud Console create a project (for example `aianimalfind-dev`). No billing account is needed.
2. **Google Auth Platform, Branding:** app name, support email, developer contact. **Audience:** user type **External**,
   publishing status **Testing**, and add **test users**: your own Google account and one more Google account for the
   "new user" checks. **Data access:** the scopes `openid` and `.../auth/userinfo.email` only (non-sensitive, so no Google
   verification is needed).
3. **Clients, Create client, application type "Web application".** **Authorised JavaScript origins:**
   `https://localhost:7101` (add `http://localhost:5101` only if you test over HTTP). **Authorised redirect URIs: none** -
   this flow has no redirect.
4. Copy the **Client ID** (`<digits>-<id>.apps.googleusercontent.com`). It is public.
5. Nothing to rotate: if you delete or replace the client, change the client ID below and restart.

### Configuration (none of it is a secret)

| Key | Default | Meaning |
|---|---|---|
| `Authentication:Google:Enabled` | `false` | Switch. Off: `POST /api/auth/google` and the test page answer `404`, Auth starts without any Google value and password login is unaffected |
| `Authentication:Google:ClientId` | - | Required when enabled; must look like `<digits>-<id>.apps.googleusercontent.com`. An enabled switch with a missing or malformed ID stops the start with one line naming only this key, before the database is touched |
| `Authentication:Google:MaxTokenAge` | `00:05:00` | How old an ID token (`iat`) may be, 1 to 10 minutes |
| `Authentication:Google:ClockSkew` | `00:01:00` | Tolerance for clock differences, 0 to 5 minutes |
| `RateLimiting:Google` | 20 per minute, 6 segments | Per client IP |

The committed `appsettings.json` keeps `Enabled` at `false` for every other environment. The committed
`appsettings.Development.json` turns Google sign-in **on** with the public client ID of the development Google project, so in
Development `POST /api/auth/google` and `/dev/google-signin` exist without any extra setting (Google's keys are fetched at the
first Google sign-in, not at start-up). To use another Google project locally pass
`--Authentication:Google:ClientId=<client id>` on the command line (or change that file locally without committing it); to
switch Google sign-in off for a run pass `--Authentication:Google:Enabled=false`.

### The contract for client authors

1. Create a random **nonce verifier**: 32 random bytes, base64url encoded without padding (exactly 43 characters). Keep it
   in memory; it is the proof that this client started this sign-in. Use a new one for every sign-in.
2. Compute `nonce = BASE64URL(SHA-256(verifier))`, the hash taken over the ASCII text of the verifier, base64url without
   padding (43 characters). Give it to Google Identity Services:
   `google.accounts.id.initialize({ client_id, nonce, callback })`.
3. When Google returns the ID token, `POST /api/auth/google` with `Content-Type: application/json` and the body
   `{ "idToken": "<the ID token>", "nonceVerifier": "<the verifier>" }` (at most 8 KB; the token is at most 4096
   characters). Any other field is ignored; a client can never ask for a role. **Never put the token in a URL.**
4. `200` returns `{ access_token, token_type, expires_in, refresh_token, refresh_token_expires_in }`.

The token is checked for: an RS256 signature by a key Google publishes, issuer `accounts.google.com`, audience equal to
your client ID, expiry, age (`iat` at most `MaxTokenAge` old), a Google account id and an email, the nonce, and finally that
Google **verified the email**. Each proof can be used **once**: presenting it again (a replay) is refused, so after every
sign-in the client needs a new verifier and a new Google token.

| Status | When | Body `detail` |
|---|---|---|
| `400` | missing or malformed fields, bad JSON | field errors (`idToken`, `nonceVerifier`) |
| `401` | any invalid proof: forged, tampered, expired, too old, wrong audience or issuer, wrong nonce, replay | "Google sign-in failed." (never the reason) |
| `401` | a genuine token whose email Google did not verify | "Your Google email address is not verified." |
| `409` | the email belongs to an account with a different Google account | "This Google account cannot be used to sign in to this account." |
| `409` | the email matches a password account that may not be linked automatically (see below) | "This email address cannot be linked automatically. Sign in with your password." |
| `409` | a concurrent request won a race twice | "The sign-in conflicted with another request. Please try again." (use a new Google token) |
| `413`, `415`, `429` | body too large, wrong content type, more than 20 requests per minute per IP | as for the other endpoints |
| `503` | Google's keys cannot be reached and none are cached | "Google sign-in is temporarily unavailable." with `Retry-After: 30`; password login keeps working |

### What happens to the account

- **New Google user:** an account is created with the role `User` only, a confirmed email, **no password**, and a link to the
  Google account id.
- **Returning user:** recognised by the stable Google account id, not by the email. If Google now reports another email, the
  stored email is not changed.
- **Existing password account with the same email (linking):** the Google account is linked, **the password is removed**,
  the security stamp changes and **every refresh session of the account is revoked**. Why: a password registered before
  anyone proved the email is not trusted to belong to the owner (someone could have registered the address first). The
  owner signs in with Google from then on; "set a password" arrives with a later feature. Access tokens that were already
  issued stay valid until they expire (at most 15 minutes). Roles are never changed by linking.
- **Which emails may be linked:** only addresses for which Google is the authority: `@gmail.com` / `@googlemail.com`, or a
  Google Workspace address whose hosted domain (`hd`) equals the domain of the email. Any other verified address that
  matches a password account gets the `409` above and nothing changes; such a person can still sign up with Google when no
  account has that email.
- **Password login of a Google-only account** (no password) is the same generic `401` "Invalid email or password." as for an
  unknown email, with the same minimum duration. Registering the email of a Google-created account is a `409`.
- **Lockout** (five wrong passwords) only guards password guessing: it never blocks a Google sign-in, and a link clears it.
- Refresh sessions are bound to the account's security stamp: a session created before a link (or before any other change
  of the stamp) cannot be refreshed. Sessions that existed before the migration of this feature have no valid binding, so
  **every existing development session needs one new login**.

### Development test page

While there is no web client, `https://localhost:7101/dev/google-signin` is a minimal page for the manual check. It exists
**only in the Development environment and only when Google sign-in is enabled** (otherwise `404`), is not part of the OpenAPI
document, and has its own relaxed security headers for that path only. It runs Google Identity Services, builds the nonce,
posts the request and shows the status and the response. The response contains **real tokens**: do not share the page or its
output. It stores nothing in the browser. The button "Send the same request again" re-posts the last body to demonstrate that
a replay is refused.

### Migration

The feature adds one EF Core migration (`GoogleSignInAndSessionStamp`): a `StampHash` column on `auth.RefreshSessions`
(existing rows get 32 zero bytes, which never match a real stamp), the unique index `UX_UserLogins_UserId_LoginProvider`
(one Google identity per account) and the table `auth.GoogleSignInRedemptions` (the single-use ledger; expired rows are
deleted by the sign-in itself, there is no job). In `Development` it is applied at start-up; see "Run Auth.Api locally".

A second, small migration (`RecordGoogleEmailAuthority`) adds the column `auth.Users.GoogleEmailAuthoritative` (`bit`, existing rows
`0`). It records whether the account's Google login came from an email that Google vouches for (see "Roles and administration").
Existing accounts get the record at their **next Google sign-in**; until then they cannot be granted Moderator or Admin.

## Roles and administration

There are three roles: `User` (every account has it, nobody grants or revokes it), `Moderator` and `Admin`. **Admin implies
Moderator** as a rule of the policies: an Admin passes every Moderator check without holding the role `Moderator`. Tokens and
`GET /api/auth/me` carry exactly the roles that are stored. A service that validates the access token offline (Main, later) must
apply the same rule itself: `RequireRole("Moderator", "Admin")` for a Moderator-protected resource and `RequireRole("Admin")`
for an Admin-protected one; it does not need to call Auth.

Only an **Admin** can use the three endpoints under `/api/auth/users` (see the API table). Auth does not trust the role claim
of the access token for them: the caller's **current** roles are read from the database on every request and checked again
inside the transaction of a change, so an Admin who was demoted a minute ago and still holds a valid token gets `403`. A
Moderator or a User gets `403` for every id, existing or not, before anything is looked up. The role in the URL or body is
exactly `Moderator` or `Admin` (case-sensitive): `User` and anything else is `400`.

- **Who can receive a staff role.** Only an account whose email address is **proven** (ADR-0041): its email is confirmed - with the
  link we send at registration (FEAT-013), by an operator in the database, or by a Google sign-in - and, when the account has a Google
  login, that login came from an email Google vouches for (an ASCII `@gmail.com` / `@googlemail.com` address, or a Google Workspace
  address in its own hosted domain). Anyone else gets `409` "The user's email address is not proven: it must be verified with the link
  we sent, or come from a Google sign-in that Google vouches for." - a password account that never opened its verification link, or a
  Google account created from a verified but non-authoritative address (a stale address of a mailbox that may now belong to someone
  else). The lookup shows the result as `staffEligibility` (`Eligible`, `EmailNotVerified`, `GoogleEmailNotAuthoritative`). A person
  who should become a Moderator registers and opens the verification link (or signs in with Google), then an Admin grants the role.
  The rule is derived from existing columns: no migration, existing hand-verified accounts are eligible at once. The first Admin
  (bootstrap) is still Google only.
- **The last Admin cannot be removed.** Revoking `Admin` while only one Admin exists is `409` "The last Admin cannot be removed.",
  also for an Admin who removes themselves. Every grant, revoke and bootstrap takes one database lock (`sp_getapplock`,
  5 seconds), so two Admins who demote each other at the same moment cannot remove both: the second call is refused with `409`
  (last Admin) or `403` (its caller already lost Admin), or `409` "Another role change is in progress. Try again." if the lock
  timed out. An Admin may remove their own `Admin` role when another Admin exists (their sessions end).
- **Idempotent.** Granting a role the user holds, or revoking one they do not, is `200` with the current roles and writes no
  "granted" or "revoked" audit entry. Known limitation: if the connection drops exactly while a grant or revoke commits and the
  database had already committed it, the automatic retry finds the role in its new state and answers `200` as a no-op, so that one
  change has no `1501`/`1502` entry (the change itself, and for a revoke the stamp and the ended sessions, are in the database).
- **When a change is felt.** A grant shows at the user's **next refresh or login** (roles are always read from the database when a
  token is issued). A revoke also changes the user's security stamp and **revokes all their refresh sessions**, so they must sign in
  again and then receive only the roles they still hold. An access token that was issued earlier stays valid until it expires
  (at most 15 minutes): this is accepted and also stated in the API description of every role endpoint.
- **User lookup.** `GET /api/auth/users` returns a page (default 20, at most 50) ordered by email; `email` is a prefix of 3 to 254
  characters (case-insensitive, matched from the start), `role` filters by role, no filter lists everyone. The response never
  contains a password hash, security stamp, lockout data or token. Every lookup is audited with the kind of filter and the number
  of results, never with the term or the list.
- **Audit and metrics.** Structured entries in the category `AIAnimalFind.Auth.Audit`: `1501` role granted, `1502` role revoked
  (with the number of ended sessions), `1503` role change refused (`LastAdmin`, `NotEligible`, `InvalidRole`, `LockTimeout`),
  `1504` role management denied (the caller lacks Admin, self-escalation included), `1505` / `1506` bootstrap applied / ignored,
  `1507` user lookup; operational `2301` (bootstrap email configured, masked) and `3502` (role lock timeout). Emails are masked
  (`b***@gmail.com`); the text of an invalid role is never logged. Counters: `auth.role_changes{operation,result}` and
  `auth.bootstrap_admin{result}`. A failing log sink never changes the outcome of a request (event `3901`).
- **Rate limit.** 30 requests per minute per caller (`RateLimiting:RoleManagement`); the limiter now runs after authentication so
  it can count per Admin instead of per address. A denied call is throttled too.

## Delete my account (FEAT-010)

`GET` and `POST /api/auth/me/deletion` let a signed-in person delete their own account (page `/account/delete` in Web, public confirmation at
`/account/deleted`). Both need a valid access token (`Authenticated`), act on the token subject only (there is no id anywhere, so nobody can
delete or probe another account), are rate limited per caller (`POST`: `account-deletion`; `GET`: its own larger `account-deletion-info` budget) and are sent with `Cache-Control: no-store`. The `POST` body is at
most 4 KB (applied before the body is read, also for chunked bodies). The `GET` says which proof is needed: `Password` for an account with a password, `ConfirmationWord` (type `DELETE`) for a
Google-only account, and `blockedReason: LastAdmin` when the caller is the only Admin.

- **Re-authentication.** The password goes through the **same attempt budget as sign-in**: an attempt is reserved before the hash is
  checked and cleared on success, so five wrong passwords lock the account for 15 minutes (`429` `reauthentication-locked` with
  `Retry-After`). A wrong, missing or misplaced proof is `400` `reauthentication-failed` naming the field. The last-Admin rule is
  checked **before** the proof is used (`409` "You are the last Admin. Make another user an Admin first.") and again under the role lock,
  so two Admins who delete themselves at the same moment cannot leave zero Admins.
- **Point of no return.** One transaction under the role lock adds `auth.UserErasures` (the pending record: the former id and times only, no
  foreign key, no email) and deletes the user; the database cascades remove roles, logins (Google subject), claims, tokens and refresh
  sessions, so no refresh is possible any more. An access token that was already issued stays valid for at most 15 minutes, but Main
  refuses every write with it (`401 account-deleted`). A second submit gets `410 account-deleted`.
- **Main erases right after the commit.** Auth calls `POST /internal/users/{userId}/erasure` on Main with a service token it signs with its
  existing RS256 key: single `aud` = `Erasure:ServiceTokenAudience`, `sub` = `Erasure:ServiceTokenSubject`, `scope=users.erase`,
  `erase_user` = that user, a unique `jti`, 60 s lifetime, no email or role. Only the erasure dispatcher mints it; no endpoint exposes it
  and no user token carries the internal audience or the scope. **Run Main when you delete an account locally**; if Main is down or slow
  the answer says `dataErasure: Pending` and the hosted retrier repeats the call (start-up scan, then backoff; it reads the database only
  while something is pending and never gives up). The warning after 7 days and the error after 25 days are in the log line `3602`.
- **Audit and metrics (no email anywhere).** `1601` account deleted (user id, method, admin flag, data-erasure state), `1602` refused
  (`LastAdmin`, `ReauthenticationFailed`, `Locked`, `LockTimeout`), `1603` Main confirmed; operational `3601` call failed, `3602` pending
  count and age, `3603` retrier database failure (exception type only), `3604` / `3605` database unavailable. Counters:
  `auth.account.deleted{method}` and the gauge `auth.erasure.pending`.
- **Migration** `AddUserErasures` (additive, one table; `Down` drops it). Web needs `AuthApi:Timeout` of **at least 30 seconds** (the delete
  call waits for the role lock and for Main; the default is 65 s).

## First Admin (bootstrap)

A fresh platform has no Admin. The owner becomes the first Admin by signing in with Google, once, while the bootstrap email is
configured. Nothing is granted by a password login, and nothing is written to a database by hand.

1. Choose the Google account of the owner. It must be a Gmail / Googlemail address or a Workspace address whose hosted domain matches
   (Google must vouch for it) and, for the dev project, one of the test users.
2. In the PowerShell window that runs Auth set the variable **in that shell only** (or pass `--RoleManagement:BootstrapAdminEmail=<address>`
   on the command line):

   ```powershell
   $env:RoleManagement__BootstrapAdminEmail = "<the owner's Gmail address>"
   dotnet run --project src/Services/Auth/Auth.Api --launch-profile https
   ```

   The start logs `Bootstrap admin email configured: o***@gmail.com` (event 2301, masked).
3. The owner signs in with Google (for example on the test page). If a password account for that address exists it is linked
   first (password removed, sessions revoked), then the account becomes Admin: the new token has the roles `User` and `Admin`
   (audit `1505`). It happens only when all of these hold: the email is configured; Google reports exactly that email and vouches
   for it; the account's own stored email is that email; and **no Admin exists**. Otherwise nothing changes (`1506` "ignored" is
   written when the owner signs in while an Admin exists).
4. Close the shell (this removes the variable) once the first Admin exists. Leaving it set is harmless, but it is personal data.

**Where the address may come from.** Only the environment variable or the command line. The address is **never committed**: if any
configuration file (`appsettings*.json`, a user-secrets file) holds the key `RoleManagement:BootstrapAdminEmail`, even empty, Auth
refuses to start, before the vault or the database is touched, with one line that names the key and the file (never the value),
exit code 1. An address that is not a single valid email also stops the start, naming only the key. The address is not a secret
(nothing goes into Key Vault) but it is logged only masked and never appears in a response.

## API gateway

`src/Gateway/Gateway.Api` is the single entry point of Web to the services: a reverse proxy (YARP) with three jobs.

| Job | How |
|---|---|
| Routing | `/api/auth/**` goes to Auth; `/api/listings/**`, `/api/my/**`, `/api/contact-requests/**` and `/api/moderation/**` go to Main. Nothing else is proxied: the internal routes (`/internal/**`), the health endpoints, the JWKS document and the API reference of a service cannot be reached through the gateway (`404`) |
| Authorization | The access token is validated with the rules of the services (RS256, `typ=at+jwt`, issuer, audience, lifetime; keys from the JWKS document of Auth). Every route names a policy: `anonymous`, `authenticated`, `staff` (Moderator or Admin) or `admin`. A protected route without a valid token is `401` and never reaches a service; a missing role is `403`. The services keep their own, finer checks (owner, live staff check, e-mail verification) |
| Rate limiting | Sliding windows per client IP: `gateway-auth` (300 per minute) on the Auth routes, `gateway-general` (1200 per minute) on the Main routes. Above the limit: `429` with `Retry-After` and a ProblemDetails body. The finer limits per endpoint and per caller stay in the services |

The route table is the `ReverseProxy:Routes` section of `appsettings.json`; the addresses of the services
(`ReverseProxy:Clusters`) and the token settings (`Jwt:Issuer`, `Jwt:Audience`, `Jwt:JwksUrl`) belong to the environment
(`appsettings.Development.json` locally). The gateway holds **no secret** and needs no `az login`. It refuses to start, with
one line that names the key and no value, when a route has no known authorization policy or rate-limit policy, when a route
is outside `/api/`, or when a service address is not a plain https origin.

| What | Value |
|---|---|
| Gateway URL | `https://localhost:7401` |
| `https://localhost:7401/health`, `/alive` | Readiness and liveness of the gateway itself: `200 Healthy` (status text only) |
| Client address | The gateway trusts `X-Forwarded-For` from loopback only (or from `ForwardedHeaders:KnownProxies` / `KnownIPNetworks`) and passes exactly one address on to the services |
| Auth is down | Protected routes answer `503 auth-keys-unavailable` with `Retry-After: 30` while the gateway has no signing keys; open routes keep working |
| A service is down | `502` (or `504` after a timeout) with a ProblemDetails body `upstream-unavailable` and the trace id; no address and no error text |
| Retry | A read (GET or HEAD without a body) is sent again, up to 2 times with a doubling, jittered wait from 200 ms, when no connection could be made. A request that changes something is never repeated |
| Circuit breaker | One per service: when at least half of 6 or more calls within 60 s fail at the transport level, the gateway stops calling that service for 15 s and answers `503 upstream-unavailable` with `Retry-After` at once; then one trial call decides. An answer of a service, whatever its status, never counts as a failure |
| Timeout | One attempt of a read waits at most 110 s for the answer to begin (`504`); other requests are bounded by the inactivity timeout of the proxy (115 s), so a service that wakes from a pause can still answer (ADR-0031). All values are in the `Resilience` section |
| Service to service | Auth calls Main (`/internal/**`) and Main calls Auth (JWKS, the live role check) directly, not through the gateway |
| Instances | The rate-limit counters are in memory: one gateway instance. Scale-out needs a shared store (hosting feature) |

## Tracing and correlation id

Web, the gateway, Auth and Main register the same set-up from `src/BuildingBlocks/Observability`
(`AddPlatformTelemetry`, OpenTelemetry): ASP.NET Core, `HttpClient` and SQL client instrumentation, plus the runtime
metrics and the `AIAnimalFind.*` meters.

- **One trace id per request.** The W3C `traceparent` header travels Web -> gateway -> Auth or Main, and the database
  call is a child span of the service span. Health probes (`/health`, `/alive`) are not traced.
- **The correlation id of the logs is that trace id.** Every JSON log line carries `TraceId`, `SpanId` and `ParentId`
  in its `Scopes`, and every ProblemDetails answer carries `traceId`. To follow one request, search the logs of all
  processes for its `TraceId`.
- **SQL spans carry the statement with placeholders only** (`TOP(?)`, `@id`): no parameter value is recorded.
- **Nothing is exported by default.** Set `OTEL_EXPORTER_OTLP_ENDPOINT` (and, if needed, the other standard
  `OTEL_EXPORTER_OTLP_*` settings) to send spans and metrics to a collector such as Jaeger, the Aspire dashboard or
  Azure Monitor. A value of `OTEL_EXPORTER_OTLP_HEADERS` that holds an API key is a secret and belongs in Key Vault.
- **Local check without a collector:** start a process with `--Telemetry:ConsoleExporter=true` and its spans are
  printed to the console.

| Process | `service.name` |
|---|---|
| Web | `aianimalfind-web` |
| Gateway | `aianimalfind-gateway` |
| Auth | `aianimalfind-auth` |
| Main | `aianimalfind-main` |

The asynchronous path keeps the trace as well: Main stores the `traceparent` of the request with the outbox row and
writes it into the `ListingStateV1` document that AiAnalysis reads.

## Running Web locally

`src/Web/AIAnimalFind.Web` is the Blazor Web App (English UI): register, sign in with a password or with Google, a protected
`/account` page, an `/admin` placeholder for the role `Admin`, and sign out. All pages are
**static server rendering** (no circuit, no WebSocket); a few small scripts under `wwwroot/js` add the show/hide password
button, a double-submit guard and the countdown after "too many attempts". Every page also works without them.

Web is a server-side "backend for frontend" (ADR-0011): the browser never talks to a service, so the services need no CORS.
Web itself reaches Auth and Main **only through the API gateway** (see "API gateway"). Web holds **no secret, no Key Vault
provider and needs no `az login`**; the settings are the address of the gateway and, for Google sign-in, the **public** OAuth
client ID.

```powershell
# Start order: Auth and Main first, then the gateway, then Web (four shells).
dotnet run --project src/Services/Auth/Auth.Api --launch-profile https     # needs az login for the vault (not for the database: LocalDB), see "Run Auth.Api locally"
dotnet run --project src/Services/Main/Main.Api --launch-profile https     # needs az login
dotnet run --project src/Gateway/Gateway.Api --launch-profile https        # needs nothing from Azure
dotnet run --project src/Web/AIAnimalFind.Web --launch-profile https       # needs nothing from Azure
```

| What | Value |
|---|---|
| Web URL | `https://localhost:7201` (`http://localhost:5201` only redirects to https) |
| Service addresses | `AuthApi:BaseUrl` and `MainApi:BaseUrl`, both `https://localhost:7401/` (the gateway) in `appsettings.Development.json`. Outside Development there is no default and the start fails with one line that names the key |
| Google sign-in | `Authentication:Google:Enabled` (`false` in `appsettings.json`, `true` in `appsettings.Development.json`) and `Authentication:Google:ClientId` (the public client ID, **the same value as in Auth's `appsettings.Development.json`**; not a secret, no client secret exists in Web). When enabled the ID must look like `<digits>-<id>.apps.googleusercontent.com`, otherwise the start fails naming the key. When disabled there is no Google button, no `/account/google` endpoint and no Google source in the content security policy. See "Google sign-in in Web" |
| Other settings | `AuthApi:Timeout` (65 s, above Auth's 60 s database connect timeout; register, login and Google sign-in do **not** use it: they wait for a cold start within `ColdStart:MaxWait`, 120 s, instead), `AuthApi:LogoutTimeout` (10 s), `ColdStart:*` (cold-start waiting, ADR-0031: `NoticeAfter` 5 s, `MaxWait` 120 s, `WarmFor` 60 s, `FailedFor` 30 s, `RetryDelay` 3 s; the page says "waking up" and polls `/wake/status`), `MainApi:UploadTimeout` (120 s), `Session:RefreshBeforeExpiry` (1 min), `Session:RefreshResultCacheDuration` (30 s), `Session:RefreshFailureBackoff` (30 s). All are validated at start |
| Cookies | `__Host-aaf.session` (the signed-in session, HttpOnly, Secure, SameSite=Lax, encrypted, ends with Auth's 14-day limit, in chunks `C1`, `C2` when it is large) and `__Host-aaf.af` (anti-forgery, SameSite=Strict). No other cookie, no browser storage |
| Data Protection keys | The session cookie is encrypted with ASP.NET Core Data Protection, application name `AIAnimalFind.Web`. On Windows the key ring is in `%LOCALAPPDATA%\ASP.NET\DataProtection-Keys` (encrypted with DPAPI); on Linux and macOS it is `~/.aspnet/DataProtection-Keys` and **not encrypted at rest** (developer machines only). If the keys are deleted, everybody is signed out |
| Instances | Run **one** Web instance: the lock that stops two tabs from refreshing the same token at the same time is in process. Scale-out needs a shared key ring and a distributed lock (hosting feature) |

The browser needs HTTPS because the cookies use the `__Host-` prefix; `dotnet dev-certs https --trust` trusts the development
certificate once. Web sends a strict content security policy (own scripts and styles only; `/login` and `/register` also allow the Google
Identity Services sources when Google sign-in is on), `nosniff`, `X-Frame-Options: DENY`,
a referrer policy, and `Cache-Control: no-store` on every page, so the Back button never shows a protected page after sign out.
HSTS is added outside Development.

### Web manual checks (Session WA)

Unit tests (`tests/AIAnimalFind.Web.UnitTests`, xUnit v3, Shouldly, Moq and bUnit for the components) cover the logic, the cookie
round trip through the real cookie handler, the headers and the markup rules. A browser, a running Auth and the Azure SQL
development database are needed for the checks below; run them once per change in **one short session** and stop Auth afterwards
so the serverless database can pause. Start Auth with `--Jwt:AccessTokenLifetime=00:02:00` (2 minutes: Web refreshes when less than 1 minute is left, so with 1 minute every request would refresh at once and the token would never be seen expiring) so that the refresh can be seen in
two minutes. Never paste a token, a cookie value or a full email into a report.

| # | Check | Expected |
|---|---|---|
| W1 | After sign in, DevTools, Application: cookies and storage | `__Host-aaf.session` is HttpOnly, Secure, SameSite=Lax, Path=/, expires in about 14 days; `__Host-aaf.af` is Strict; local storage, session storage and IndexedDB are empty; the page source contains no token (`eyJ`) |
| W2 | Open `/`, `/login`, `/register`, `/access-denied` and an unknown path with the console open | No content security policy violation; the response headers carry the policy and `Cache-Control: no-store`; no request goes to another origin |
| W3 | Register a new test account | You land on `/account` ("Welcome, ...") and the header shows the email and `User` |
| W4 | Start Web with `--Logging:LogLevel:AIAnimalFind.Web=Debug` to see EventId 7201. Two tabs on `/account`, wait more than 2 minutes, reload both together (twice) | Both stay signed in; Auth's log shows one refresh (1201) per rotation and no reuse (1203) |
| W5 | Close the browser completely and open `/account` after more than a minute | Still signed in |
| W6 | Sign out and press Back. Then sign in again, stop Auth and sign out | After sign out Back shows the anonymous page; with Auth stopped you land on the home page with "You were signed out on this device." |
| W9 | Keyboard only at 360 px width, with a screen reader: `/login` and `/register` | Skip link, labels, show/hide button (name and pressed state), messages next to the fields and announced, the header menu opens as a disclosure, no horizontal scroll |
| W10 | After the session, search the console output files of Web and Auth for `eyJ`, `refresh_token`, a password you typed and the full test email; delete the files | No match (an email only appears masked, `a***@example.com`) |

The check for a session ended by a revoked role (W7) needs an Admin who can revoke a role, and Admin accounts are Google-only, so
it runs with the Google checks below (Session WB).

### Google sign-in in Web

The Google button is shown on `/login` and `/register` (the official Google Identity Services button, English, explicit click, no
One Tap). The page script creates a **new nonce verifier for every attempt** (32 random bytes, base64url) and keeps it in one
JavaScript variable only: it is never written to the page, a cookie, browser storage, a URL or a log. The script sends the Google ID
token and the verifier once, as JSON, with the anti-forgery header, to Web's own `POST /account/google`; Web forwards them to Auth's
`POST /api/auth/google`, reads the account with `GET /api/auth/me`, and sets the same session cookie as a password sign-in. Web sends
no role; the roles are what Auth returns. Under the button a fixed note says that signing in with Google links an existing password
account with the same Gmail address and that the password then stops working.

**One-time human step (Google Cloud console).** Open the existing Development OAuth client (the one Auth uses) and add
`https://localhost:7201` to **Authorised JavaScript origins**. No redirect URI and no secret are needed. If the Google button reports an
origin mismatch, also add the port-less `https://localhost`. While the Google project is in **Testing** mode only the listed test users
can sign in (the two FEAT-003 test accounts). Web uses the same public client ID as Auth, so Auth's `Authentication:Google:ClientId`
check (`aud`/`azp`) accepts the token without any change in Auth.

Google sign-in is off whenever `Authentication:Google:Enabled` is `false` (start Web with `--Authentication:Google:Enabled=false` to see
the password-only pages). If Google or its script cannot be reached, the area shows "Google sign-in is not available right now." and the
password form keeps working.

Manual checks of Session WB (browser, real Google, Auth against the development database, one short session):

| # | Check | Expected |
|---|---|---|
| W2 (Google part) | `/login` and `/register` with the console open; then `/`, `/account` | The button renders, the note under it reads exactly the approved text, no content security policy violation; the response headers of exactly these two pages carry the Google policy, `Referrer-Policy: strict-origin-when-cross-origin` and `Cross-Origin-Opener-Policy: same-origin-allow-popups`; every other page has the default policy and loads nothing from Google |
| W8 | Sign in with a Google test account on `/login` (and once on `/register`); sign out; sign in again; stop Auth and try once; start Auth and retry | You land on `/account` with your Gmail address and `User` in the header; storage is empty and no ID token or verifier is in a URL or cookie; one `POST /account/google` with a JSON body per attempt; the retry sends a **different** `nonceVerifier` (compare in the Network tab, do not copy it); with Auth stopped you see "Sign-in is temporarily unavailable. Please try again in a moment." |
| W8b | DevTools, block `accounts.google.com`, reload `/login` | "Google sign-in is not available right now."; the password form works |
| W7 | A Moderator role is granted to the second test account by the Admin (Auth's `/dev/google-signin` page and Scalar), then revoked; reload `/account` in the second account's browser after the access-token lifetime | The header shows `Moderator`; after the revoke you are sent to `/login` with "Your session has ended. Please sign in again." |
| W10 | Search the console output files of Web and Auth for `eyJ`, `idToken`, `nonceVerifier`, `credential` and both full Gmail addresses; delete the files | No match |

## Running Main locally

`src/Services/Main/Main.Api` is the core API (ADR-0012..0015). In this first slice it publishes a listing (`POST /api/listings`,
multipart), shows one (`GET /api/listings/{id}`), serves its photos (`GET /api/listings/{id}/photos/{photoId}`) and lists the
signed-in person's own listings (`GET /api/my/listings`) and searches the Active ones (`GET /api/listings`, anonymous). OpenAPI 3.0 is at `/openapi/v1.json` and the Scalar UI at `/scalar`
(Development only). Web is the only caller: the browser never talks to Main or to storage.

**Main has no secret and no Key Vault provider.** The database and the photo storage both use your Entra identity, so there is
nothing to put in a vault, in user-secrets or in a file. What Main needs on your machine:

- Azure CLI signed in to the right tenant (`az login --tenant <tenant-id>`); Main uses the `ChainedTokenCredential` of ADR-0008
  (never `DefaultAzureCredential`): in Development the Azure CLI only, elsewhere the CLI and then the system-assigned managed identity.
- **Storage Blob Data Contributor** on the container `photos` of the storage account in `Storage:BlobEndpoint` (INFRA-003 grants it
  to the developer account). Without it the first photo upload fails with "Publishing is temporarily unavailable".
- Your public IP address in the firewall of the SQL server (INFRA-003 / INFRA-001 process; the storage account accepts all networks,
  that is a recorded accepted risk, access is Entra-only and shared keys are off).
- Auth running (Main fetches Auth's public signing keys from its JWKS address on the first request that carries a token).

```powershell
# Start order: Auth, then Main, then Web (three shells).
az login --tenant <tenant-id>
dotnet run --project src/Services/Auth/Auth.Api --launch-profile https
dotnet run --project src/Services/Main/Main.Api --launch-profile https
dotnet run --project src/Web/AIAnimalFind.Web --launch-profile https
```

| What | Value |
|---|---|
| Main URL | `https://localhost:7301` (`http://localhost:5301` only redirects to https); readiness at `/health`, liveness at `/alive` |
| Settings (none is a secret) | `ConnectionStrings:MainDb` (Entra auth, no password), `Storage:BlobEndpoint`, `Storage:PhotosContainer`, `Jwt:Issuer`, `Jwt:Audience`, `Jwt:InternalAudience`, `Jwt:InternalCaller`, `Erasure:*` (retry backoff and warning thresholds of the account erasure), `AuthApi:BaseUrl`, `Listings:*` (limits), `RateLimiting:*`, `ForwardedHeaders:*`, `Database:ApplyMigrationsOnStartup`. The non-secret development values are in `appsettings.Development.json`; outside Development there are no defaults and a missing or invalid value stops the start with one line that names the key |
| Web side | `MainApi:BaseUrl` (`https://localhost:7301/` in Web's `appsettings.Development.json`); missing or not https stops Web with one line naming the key. `MainApi:Timeout` (10 s) and `MainApi:UploadTimeout` (120 s) are optional |
| Listing state sweep | Every start of Main reads the outbox once and delivers rows that are still pending (listing state documents for the AI service). That is one read of the Main database, so a paused serverless database wakes up once per start |
| Credentials | A config value that carries a password, key or token is refused at start (the connection string must use `Authentication=Active Directory ...`; the storage endpoint must be a plain https address) |

### Migrations (shell only)

`Database:ApplyMigrationsOnStartup` is **`false` in every environment**: starting Main never changes the database, so a
forgotten `dotnet run` cannot alter the shared development schema and a serverless database that is paused is not woken just to
check a migration history. Apply a migration by hand, from your shell, with your own `az login`:

```powershell
dotnet ef migrations list --project src/Services/Main/Main.Infrastructure --startup-project src/Services/Main/Main.Api
dotnet ef database update --project src/Services/Main/Main.Infrastructure --startup-project src/Services/Main/Main.Api `
  --connection "Server=<sql-server>.database.windows.net;Database=main;Authentication=Active Directory Default;Encrypt=Strict;Connect Timeout=60"
```

`dotnet ef migrations add` needs no `az login` and no network: a design-time factory gives it a context with a placeholder
connection string that is never opened. The connection string above has no secret, but keep it in the shell and out of files.
The first migration is `InitialMainSchema` (schema `main`: `Authors`, `Listings`, `ListingPhotos`, `OutboxMessages`, the filtered
indexes, the spatial index on the public location and the check constraints).

### Serverless database

The development database auto-pauses when idle, so the first call after a pause can take up to about a minute (a page that reads
waits 5 s, then shows "The service is waking up" and reloads itself when ready; sign-in and publishing wait up to
`ColdStart:MaxWait`, 120 s). The free monthly allowance is limited: stop
Main (and Auth) when you are done so the database can pause.

### Match score and tiers (FEAT-022, ADR-0034)

The AI score of a pair is `appearance x distance factor x time factor`, rounded to 3 decimals and stored from 5 %:

- distance factor `0.92^(km / 15)` (8 % lost per 15 km, compounding);
- time factor `0.93^(days / 14)` when the Found date is on or after the Lost date, `0.5^(|days| / 7)` when it is before;
- there is no fixed radius or date window. The SQL search bound is derived from these settings and the stored minimum (about 541 km,
  580 days after the loss, 31 days before with the defaults) and can never exclude a pair of 5 % or more. The SQL ranks by the same
  formula (`RankScore`), the C# scorer decides what is stored.

AiAnalysis `Matching` keys (no secret, code defaults): `TopK` 60, `MaxStored` 50, `DistanceStepKm` 15, `DistanceLossPerStep` 0.08,
`LateStepDays` 14, `LateLossPerStep` 0.07, `EarlyHalfLifeDays` 7, `StoredMinScore` 0.05, `SimilarityFloor` 0.30,
`SimilarityCeiling` 0.90, `MaxCounterpartRewrites` 100. **Removed keys:** `RadiusMetres`, `WindowBeforeLostDays`,
`WindowAfterLostDays`, `Weights:*`, `GeoDecayKm`, `LateFoundDecayDays`, `EarlyFoundDecayDays`, `MinScore`.

Main `MatchDisplay` section: `TierBordersPercent` (default `[30, 20, 10, 5]`, strictly descending) and `MaxItems` (50).
`GET /api/listings/{id}/matches?tier=N` returns the tiers 0 to N (best first) plus `shownTier`, `hiddenCount`, `nextTier`; the page
shows tier 0 and a plain link "Show less likely matches (n more)". Staff see every pair from 5 % at once.

**Release note:** stored pairs are not recomputed in bulk. Old additive scores (50 % and more) coexist with new ones until each
listing's next run replaces all its pairs together. Main logs one Information event `ChipMatchFound` (EventId 8775, two listing ids,
never the chip number) when a save finds a chip match.

Manual check M-22.1 (one short read-only session against the dev `ai` database: the new SQL, `RankScore` against the C# score, the
plan) and the live checks L-22.0 to L-22.6 after the rollout are listed in the feature plan (local only).

### Main manual checks (Session MA)

Unit tests cover the logic, the endpoints on a `DefaultHttpContext`, the OpenAPI document, the headers and the hygiene rules.
What needs the real services is a short manual session, run once per change against the development database and storage and
then stopped. The run sheet is `MA1`..`MA12` in the feature plan (`docs/features/FEAT-005-pet-listings/03-tech-plan.md`, local
only): offline smoke (MA1, MA2), the migration against the real database (MA3), publishing a Found listing from a phone
width with a GPS-tagged photo (MA4), the stored blobs and the absence of EXIF (MA5), the outbox and location rows (MA6), a Lost
listing without a photo (MA7), the server-side messages with JavaScript off (MA8), the 30 MB limit (MA9), the daily limit (MA10),
anonymous viewing and the Auth-outage behaviour (MA11) and the log search for personal data (MA12). Never paste a token, a cookie
value, a chip number or an exact coordinate into a report.

### Contact and manage-your-listing checks (Session MB)

> **Superseded by FEAT-008 PR 4 (private contacts):** the contact endpoint, the `contact`/`contactPerIp` rate limits and the `ShowEmail`/`ContactPhone` columns are gone (migration `RemoveListingContact`); the detail page says "Contact requests are coming soon". Checks MB4 and MB5 below no longer apply.

Contact consent, edit with the row version, close, reopen and delete are covered by unit tests down to the SQL text. What needs the
real database and storage is the second short session (`MB1`..`MB9` in the feature plan, local only), run against the same
development database as Session MA (**no new migration in this PR**: every column exists since `InitialMainSchema`): editing a
listing with a new photo (MB1), saving from two tabs so the real `rowversion` answers "This listing was changed elsewhere" (MB2),
removing the only photo of a Found listing (MB3), sharing the email and a phone number and checking that a second user sees them
while a visitor sees "Sign in to see contact details" and neither the page source nor the network log contains them (MB4),
withdrawing the consent so that `ContactPhone` is `NULL` (MB5), closing with a reason and opening the URL and a photo URL as a
visitor (MB6), reopening (MB7), deleting through the confirm page and checking that the blobs are gone and `IsDeleted = 1` (MB8),
and a second user trying the edit, close and delete URLs of the first user's listing (MB9). Never paste a phone number, an email
or a token into a report.

Known limitations: if the storage fails after a delete has committed, the blobs of that listing stay behind (never served; the id
pairs are in log event 8201); a text-only edit that is retried after a lost commit answer cannot tell its own save from a
concurrent change and may answer "changed elsewhere" although it was saved.

### Browse and search checks (Session MC)

Anyone may browse the Active listings without signing in: `GET /api/listings` in Main (anonymous, 60 requests per minute per
client address, `RateLimiting:Search`) and the page `/listings` in Web (a plain GET form with filters for type, species, a date
range, up to 5 words of text and a search point with a radius of 1 to 100 km; "Use my current location" fills the point, the
numbers can be typed; sort by newest or, with a point, by distance; 20 cards per page). The distance filter, the distance sort and
the "About 2.1 km away" on a card all use the approximate public point (rounded to about 300 m, ADR-0015), never the exact
location, which no search response contains. **No new migration** (the filtered indexes and `SIX_Listings_PublicLocation` exist
since `InitialMainSchema`; the search reads through a keyless SQL-query type that is excluded from migrations). The query shape,
the validator and the page are covered by unit tests down to the SQL text. What needs the real database is the third short session
(`MC1`..`MC5` in the feature plan, local only), run against the same development database as before: three Lost listings at
about 2 km (cat), 30 km (cat) and 1 km (dog) from a chosen point (MC1), the page at 360 px with the species and radius filter,
then type Found and the last 7 days, then a filter that matches nothing (MC2), closing one listing and searching again (MC3), the
spatial index being usable by the distance predicate (`SELECT ... WITH (INDEX(SIX_Listings_PublicLocation))`, no error 8635, MC4)
and 61 requests in a minute answered with 429 and `Retry-After` on the 61st (MC5). Never paste a coordinate of a real person into a
report.

### Reports and moderation (Session MD)

A signed-in user can report an Active listing of someone else (`POST /api/listings/{id}/reports`, page `/listings/{id}/report`,
one report per listing and user, 10 per rolling hour). Moderators and Admins work in `/admin/listings/reports` (queue, 20 per
page) and `/admin/listings/{id}` (staff view with the exact location, the author email, reports and the audit trail; remove,
restore and dismiss each need a reason of 1 to 500 characters). **Auth must be running for staff actions:** Main checks the
caller's current role with Auth `GET /api/auth/me` on every moderation request (and for the staff view of the public detail), so
a revoked Moderator gets 403 at once and an Auth outage answers 503 `role-check-unavailable` ("Moderation is temporarily
unavailable. Try again later."); the public detail and photo endpoints then fall back to the public view. Moderation requests are
limited to 60 per minute per account (`RateLimiting:Moderation`). New migration `ListingReportsAndModeration` (additive:
`ListingReports`, `ModerationActions`). The manual session `MD1`..`MD8` (feature plan, local only) covers the migration down and
up, a report, the queue, remove with the author view, restore and dismiss, role revocation and an Auth outage.

### Account erasure: the internal route (FEAT-010)

When a user deletes the account, Auth calls Main to erase everything Main holds about that user. **Run Main when you delete an
account in local development**: if Main is down the deletion still succeeds in Auth, the call stays pending and Auth repeats it with
backoff when Main is back (Main being down is not an error for the person).

`POST /internal/users/{userId}/erasure` is an **internal** service-to-service route. It is not in OpenAPI or Scalar on purpose (it is
not part of the public API). It accepts only a short-lived service token signed by Auth with the audience `Jwt:InternalAudience`
(`aianimalfind-main-internal`), `sub` equal to `Jwt:InternalCaller` (`service:auth`), `scope` `users.erase`, a `jti`, and an
`erase_user` claim equal to the `{userId}` of the route (a token minted for one user cannot erase another); the clock skew of this
scheme is 30 s. A user access token is refused (401), a service token for another caller, scope, user or without `jti` is refused (403). **Hosting must block `/internal/*` at the ingress** so the
route is never reachable from the internet (no hosting exists yet; note this for the first hosting change request).

In one transaction under the user's lock Main turns the author into a tombstone (id and times only, no email), hard-deletes every
listing of that user in any status with its photos, the reports about those listings and their pending `PhotoUploadedV1` messages
(which hold the exact point), removes the comment of the user's reports on other listings and the user's email from the moderation
audit rows, and records a `ListingErasedV1` outbox row and a pending photo-folder erasure per listing. The Blob folders
`listings/{id}/` are **not** deleted inside the request: after the commit the call only signals the in-process retrier, which deletes
each folder asynchronously from the persisted `PhotoFolderErasures` rows and removes the row when the folder is gone (a failure keeps the
row; backoff from `Erasure:RetryBackoff`, never gives up, warning after `Erasure:WarnAfter`, error after `Erasure:ErrorAfter`; it reads
the database only while something is pending). A still-valid access token of an erased account is refused by create, edit and report
with 401 `account-deleted`. New migration `AccountErasure` (additive except that `ModerationActions` loses its foreign key to
`Listings`; `Down` works only before the first erasure). The manual checks are part of the FEAT-010 session and are not repeated here.

### Outgoing e-mail (FEAT-011, foundation)

Main sends e-mail through the `AIAnimalFind.Email` building block (`src/BuildingBlocks/Email`, ADR-0023). Nothing queues a mail yet: the
`main.EmailOutbox` table (migration `AddEmailOutbox`, additive) and the in-process dispatcher are the foundation for the contact requests
that follow in later PRs. The outbox holds **ids only** (kind, recipient user id, counterpart user id, request id); the dispatcher reads the
address from `main.Authors` when it sends, so an erased account is never mailed and no address sits in a queue.

| Key | Where | Meaning |
|---|---|---|
| `Email:Provider` | `appsettings.json` = `Acs`; `appsettings.Development.json` = `Pickup` | `Acs` sends through Azure Communication Services with Entra ID (no key, no secret); `Pickup` writes `.eml` files and needs no Azure. **`Pickup` is refused outside Development.** |
| `Email:AcsEndpoint` | not set yet | For `Acs`: `https://<name>.communication.azure.com`, no port, path, query or credentials. Set it after the INFRA change request for ACS Email is deployed. |
| `Email:SenderAddress`, `Email:SenderDisplayName` | Development file / hosting | The sender (`DoNotReply@<guid>.azurecomm.net` for the Azure-managed domain). A service address, not a person's. |
| `Email:WebBaseUrl` | Development file = `https://localhost:7201` | The https origin of Web; every link in a mail is built from it. `http` only for localhost in Development. |
| `Email:PickupDirectory` | optional | Absolute folder for the `.eml` files; default `%LOCALAPPDATA%/AIAnimalFind/mail` (outside the repository: the files hold real test addresses). |
| `Email:MaxPerMinute` / `Email:MaxPerHour` | `5` / `10` | The send budget (the Azure-managed ACS domain allows exactly this for the whole subscription); the rest of the queue waits. |
| `Email:Backoff` | `1 min, 5 min, 30 min, 2 h, 6 h, 12 h` | Wait after a failed attempt; the last step repeats. A 429 answer pauses all sending for the provider's `Retry-After`. |
| `Email:LeaseDuration` | `00:15:00` | How long a claimed row stays hidden from another dispatcher; must be longer than the 10-minute pass cap (2 h at most). |
| `Email:PermanentFailureCodes` | optional | ACS error codes (HTTP 400) that mark a mail as never sendable; built-in list when empty. |

A missing or invalid value stops the start with one line naming only the key. The dispatcher reads the database once at start-up and then
only when a mail is due or a producer signals new work (no timer while the outbox is empty, so the serverless database can pause). New log
events 8801-8806 and metrics `main.emails.*` carry ids and codes, never an address, a title or a body. The checks that need the database or
real mail are in the FEAT-011 manual-checks file (local only).

### Contact requests (FEAT-011, request core, answers and expiry)

Main owns contact requests (`main.ContactRequests`, `main.ContactRequestListings`, migration `AddContactRequests`, additive). A signed-in person asks the
author of an Active listing to exchange e-mail addresses; the request must attach one to three of their own Active listings and carry their consent
(no free text). Nothing is shared before the author accepts. The row is also the consent
record. Eight endpoints under the tag **ContactRequests** (OpenAPI 3.0 + Scalar), all `Authenticated`, all `Cache-Control: no-store`; Moderator and Admin have no
extra rights, and anyone who is not a party of a request gets the same 404 `contact-request-not-found`:

| Route | Rate limit | What it does |
|---|---|---|
| `GET /api/listings/{id}/contact-eligibility` | `read` | The button state: `Available` (+ own Active listings), `OwnListing`, `NotContactable`, `NoEligibleListing`, `RequestOpen`, `CoolDown`, `AlreadyShared`, `DailyLimit`. Never 404. |
| `POST /api/contact-requests` | `contact` (20 / h per account, every attempt counts) | Sends a request. 4 KB body cap. 201 + `Location`; 400 field codes `consent.required`, `consentVersion.unknown`, `attachments.required\|too-many\|duplicate`; 409 `listing-not-contactable`, `own-listing`, `attachment-not-eligible`, `contact-request-open`, `contact-cooldown`, `contact-already-shared`, `try-again`; 429 `contact-daily-limit`. |
| `GET /api/my/contact-requests?box=received\|sent&page=` | `read` | The caller's own list, 20 per page, `{ items, page, pageSize, total }`. The requester sees `Open`, `Accepted`, `Withdrawn` or `NotAccepted` and **no closing time**: a decline cannot be told from an expiry. |
| `GET /api/my/contact-requests/summary` | `read` | `{ receivedOpen }` for the menu badge. |
| `GET /api/my/contact-requests/{id}` | `read` | Author view (`box = received`, always `attached` cards, closing time) or requester view (`box = sent`, status only). |
| `POST /api/my/contact-requests/{id}/withdraw` | `write` | The requester takes back an Open request (the author is not told); idempotent (`changed = false`). |
| `POST /api/my/contact-requests/{id}/accept` | `write` | The **author** agrees: one conditional statement (still Open, not past its expiry, target Active and at least one attached listing Active) stores the consent time and queues exactly two `ContactAccepted` e-mails, one per person. Answer `{ status, changed, emailDelivery }` (`Pending` right after). Final and idempotent: an answered or ended request answers 200 `changed = false` with its current status and sends nothing. If the listing is no longer Active the request is cancelled instead (`changed = false`, status `Cancelled`) and the requester gets the "not accepted" e-mail. 4 KB body cap; the token must carry an e-mail (the author's address is refreshed from it). |
| `POST /api/my/contact-requests/{id}/decline` | `write` | The **author** says no. The requester gets the same "not accepted" e-mail as after an expiry and cannot tell them apart; the same 24 hour wait starts. Final and idempotent like accept. |

`availableAgainAt` (409 `contact-cooldown`, 429 `contact-daily-limit`) is a problem member in ISO 8601 UTC (`2026-10-29T14:30:00Z`); `Retry-After` agrees with it.
An Open request past its `ExpiresAt` is Expired for every reader (to the minute) without a write. The **expiry worker** (`ContactRequestExpiryWorker`, a hosted
service like the e-mail dispatcher) stores the expiry and queues the "not accepted" e-mail: one scan at start-up, then it sleeps until the earliest expiry of an Open
request plus `ContactRequests:ExpiryBatchDelay`, or until a new request is sent; with no open request it waits for the signal only (no timer, so a paused serverless
database is not woken). A request that is answered or withdrawn keeps its earlier wake-up scheduled, so one extra empty pass can wake the database at the old expiry time; sleeps are capped at one day. Each pass also purges finished requests that were not accepted (declined, expired, cancelled) 30 days after they closed - with their
attachments and e-mails - and e-mail rows (except `ContactAccepted` ones) that failed for good more than 30 days ago; Accepted requests (the consent record) are never purged by age. A write that
meets an overdue request before the worker does stores the expiry itself. When a listing leaves Active (owner close or delete, moderator remove) the same transaction cancels its Open requests (and those whose
attached listings are all gone) and queues that e-mail; an owner delete also removes the Accepted requests. Reopening never revives a request. The account
erasure (FEAT-010) now also deletes every request, attachment and queued e-mail of the account and queues a neutral "not accepted" e-mail (no listing data) for
the people whose open requests asked it. The public listing detail gains `contactable` (false when the author's account is erased).

| Key | Default | Meaning |
|---|---|---|
| `ContactRequests:LifetimeDays` | `7` | How long the author has to answer. |
| `ContactRequests:DailyLimit` | `10` | Requests per rolling 24 hours per person, whatever became of them (the Web text "Daily limit reached (10)" follows this value). |
| `ContactRequests:CooldownHours` | `24` | Wait after a request that was not accepted (decline, expiry, cancellation, withdrawal) before asking about the same listing again. |
| `ContactRequests:MaxAttachments` | `3` | Own listings a request may attach. |
| `ContactRequests:ConsentVersion` | `1` | The consent text version the form shows; another value is refused. |
| `ContactRequests:ExpiryBatchDelay` | `00:15:00` | Expiries closer than this are one worker pass; the "not accepted" e-mail follows an expiry by up to this long. |
| `ContactRequests:RetentionDays` | `30` | How long finished, not accepted requests (and failed e-mail rows) are kept before the purge. |
| `RateLimiting:Contact` | `20` per `01:00:00` | The send limiter. |

Log events 8811-8823 and metrics `main.contact_requests.*` carry ids and codes only. The migration is **not applied** by any test; the checks that need the
database are in the FEAT-011 manual-checks file (local only).

## Testing

**Policy: unit tests only.** The Auth suite (`tests/Auth.UnitTests`, xUnit v3, Shouldly, Moq) runs without Docker, a
database, Azure or Key Vault (the vault connector and the credential are mocked or never constructed). There are no
integration tests. The one exception is two end-to-end browser tests of Web (`tests/AIAnimalFind.Web.E2ETests`,
Playwright), which run only when `E2E_BASE_URL` points at a running system and are skipped otherwise, also in CI. Logic is tested through its seams:
handlers are called as methods, ASP.NET Identity runs for real over an in-memory store, the refresh-token rules run over
a mocked or in-memory repository, and endpoint wiring (authorization, rate-limit policy, status codes, filters) and the
generated OpenAPI 3.0 document are asserted on a host that is built but never started. Every acceptance test carries
`[Trait("AC", "US-n/Sk")]` (FEAT-001), `[Trait("AC", "FEAT-002/US-n/Sk")]` (FEAT-002) or `[Trait("AC", "FEAT-003/US-n/Sk")]`
(FEAT-003; these features re-use the story numbers), and a test keeps those tags consistent with the stories. Unit tests do
not cover the live vault: the manual checks M4 and M19 do. The Google sign-in tests build fake Google ID tokens in memory and
sign them with throw-away RSA keys (a second key plays the attacker); they never contact Google, Azure or a database. What
they cannot show (the real Google keys and sign-in, the SQL of the replay ledger and of the session revoke, the migration)
is covered by M5b, M20, M21a, M24 and M25. The role management tests run the real rules over a fake database (the role lock, the
revoke and the stamp are SQL: M22 and M23), and their authorization matrix evaluates the real endpoint metadata and policies with a
fake source of the current roles; the bootstrap rule and the configuration-source guard are tested with fake addresses
(M21b needs the real Google sign-in, M26 is an offline smoke).

The Web suite (`tests/AIAnimalFind.Web.UnitTests`, xUnit v3, Shouldly, Moq, bUnit) follows the same policy: components are rendered with bUnit, the session cookie runs through the real ASP.NET Core cookie handler with an in-memory key ring and a fake clock, Auth is a Moq mock or a stub HTTP handler, and tests carry `[Trait("AC", "FEAT-004/US-n/Sk")]` (checked by `AcceptanceTraceabilityTests`). The JavaScript, browser cookie handling, CSP enforcement in a browser and the multi-tab refresh against a real Auth are the manual checks above.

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
with these process environment variables of that shell only: `$env:KeyVault__Uri` (the vault URI, for example the
development vault) and `$env:Jwt__Issuer` (for example `https://localhost:7101`), after `az login --tenant <tenant-id>`.
**Do not set any secret as an environment variable** (`ConnectionStrings__AuthDb`, `Jwt__SigningKey__PrivateKeyPem`): the
service rejects it and stops, because the secrets come only from the vault. The in-memory rate limiter is per process, so
**restart the service before M6**; registration allows only 10 requests per hour per IP.

| ID | Check | Steps | Expected |
|---|---|---|---|
| M1 | Healthy against the dev DB | Start (Development, DB awake); `curl.exe -s -i -k $base/health` and `/alive` | `200` body `Healthy` within 30 s of the start (the first start after a pause takes about a minute); `/alive` `200`; JSON log lines in the console |
| M2 | Production hardening and unhealthy dependency | Production run against the real vault and database (see "Production run" above: `KeyVault__Uri`, `Jwt__Issuer`, no secret variable). Request `/health` (`200` is **not** guaranteed locally, see the note below), `/alive`, `/openapi/v1.json`, `/scalar`, `/does-not-exist`; for HSTS `curl.exe -s -i -k --resolve auth.test:7101:127.0.0.1 https://auth.test:7101/alive`. Then switch Wi-Fi off and request `/health` again; switch Wi-Fi on | `/health` is `200` or `503` with body exactly `Unhealthy` (see the note below), and `503` while offline; the process keeps running either way (the secrets were read once at start-up); `/alive` `200`; docs `404`; `404` is `application/problem+json` with `traceId` and no stack trace; `Strict-Transport-Security` present for `auth.test`; **no `Server` header**; the console log has a warning with the connection failure (not in the response) |
| M3 | OpenAPI document and Scalar | Development; open `$base/openapi/v1.json`; open `$base/scalar` with the browser console open | `openapi` starts with `3.0`; title `Auth.Api`; exactly the 13 paths of `contracts/openapi/auth.v1.json` (12 when Google sign-in is disabled: `/api/auth/google` is added only when it is enabled; never `/health`, `/alive`, `/openapi`, `/scalar` or `/dev/google-signin`); every operation has summary, description, request example (where there is a body), response example and error codes; `security` exactly on the operations that need a signed-in user, as in `contracts/openapi/auth.v1.json` (the `/api/auth/users` operations under tag `Users`); no private key material; Scalar renders with no console errors |
| M4a | `KeyVault:Uri` missing | Production run without `KeyVault__Uri` (no Azure call is made) | Exit code 1; one line `Auth.Api start-up failed: Missing required configuration 'KeyVault:Uri'. ...`; nothing else printed |
| M4b | Secret missing or disabled in the vault | Vault owner only: `az keyvault secret set-attributes --vault-name kv-aianimalfind-dev-sdc2 --name ConnectionStrings--AuthDb --enabled false`; start in Development; afterwards `--enabled true` again | Exit code 1; the stderr line `Auth.Api start-up failed: ...` names `ConnectionStrings:AuthDb` and the secret `ConnectionStrings--AuthDb`; no value. The host may first log the same validation failure ("Hosting failed to start") as a JSON line; confirm that line also contains no value |
| M4c | Vault unreachable or wrong name | `$env:KeyVault__Uri = "https://kv-aianimalfind-nope-sdc2.vault.azure.net/"`; start; remove the variable | Exit code 1 within about 30 seconds; the message says the vault is unreachable and names `KeyVault:Uri`; no fallback to another source |
| M4d | Not signed in | `$env:AZURE_CONFIG_DIR` = a new empty temporary folder (the CLI then has no account; your real login is untouched); start Development; remove the variable | Exit code 1; the message says to run `az login`; no token in the output |
| M4e | Secret supplied by another source | `$env:Jwt__SigningKey__PrivateKeyPem = "x"`; start; remove the variable | Exit code 1; the message names `Jwt:SigningKey:PrivateKeyPem` and "environment variables"; the value `x` is not printed |
| M4f | `AZURE_TOKEN_CREDENTIALS` has no effect on the vault credential | `$env:AZURE_TOKEN_CREDENTIALS = "EnvironmentCredential"`; start Development (signed in with `az login`); remove the variable | The vault load is unaffected: event 2201 is logged and lists both secrets (the credential chain is fixed in code and uses the CLI login). **Known residual risk (TL-9):** a SQL driver chain `Authentication=Active Directory Default` is redirected by the variable. Since FEAT-019 a local Auth.Api uses LocalDB (integrated security), so this applies to Auth only when you point `Database:DevelopmentConnectionString` at an Azure SQL string, and to a local Main (whose database still uses Entra); start-up then fails later with an unhandled `SqlException` (stack trace, exit code non-zero, no request served, no secret in the output). That is expected here; hosted, the connection uses the managed identity. Remove the variable afterwards |
| M5 | Migrations, schema, seed, restart, rollback, hash storage | Empty database; start in Development. Query with Azure Data Studio or any SQL client signed in with Entra: `SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID('auth')`, `SELECT Name FROM auth.Roles`, `SELECT name, is_unique, has_filter, filter_definition FROM sys.indexes WHERE object_id = OBJECT_ID('auth.Users')`, `SELECT name FROM sys.columns WHERE object_id = OBJECT_ID('auth.Users') AND name LIKE 'Phone%'`, `SELECT MigrationId FROM auth.__EFMigrationsHistory`. Restart and re-run the roles query. After a login: `SELECT TOP 3 DATALENGTH(TokenHash) FROM auth.RefreshTokens`. Stop the service; `dotnet ef database update 0 --connection "<dev connection string>" ...`, then `dotnet ef database update --connection "<dev connection string>" ...` | Tables `Users, Roles, UserRoles, UserClaims, UserLogins, UserTokens, RoleClaims, RefreshSessions, RefreshTokens` plus the history table, all in schema `auth`; exactly `User`, `Moderator`, `Admin` (still 3 after the restart); unique filtered index `UX_Users_NormalizedEmail`; no phone columns; one migration row; token hashes are 32 bytes and there is no plain-token column; rollback to 0 and re-apply both succeed |
| M6 | Rate limits over HTTP | Restart first. Register 11 times with an invalid body (for example `{"email":"x","password":"y"}`), login 21 times with a body that lacks the password, refresh 31 times with `{"refreshToken":"x"}` (logout counts toward the refresh limit); with Google sign-in enabled also `POST /api/auth/google` 21 times with the body `{"idToken":"x","nonceVerifier":"y"}` (rejected as malformed before any key is loaded: nothing is sent to Google or the database) | The 11th register, the 21st login, the 31st refresh and the 21st Google call return `429` with `Retry-After` and a problem body; the first calls return `400`, `400`, `401` and `400` (field error on `nonceVerifier`) |
| M7 | Lockout end to end | Register `lock-1@example.com`; five logins with a wrong password; then the correct password; then `UPDATE auth.Users SET LockoutEnd = DATEADD(minute, -1, SYSDATETIMEOFFSET()) WHERE NormalizedEmail = 'LOCK-1@EXAMPLE.COM'` (or wait 15 minutes) and log in again; meanwhile log in as another user | The correct password while locked returns `401` with the same body as a wrong password; after the lockout ended `200`; the other user gets `200` |
| M7b | Parallel wrong passwords lock the account | Register `lock-2@example.com`; send 10 wrong-password logins at the same time (`1..10 \| ForEach-Object -Parallel { curl.exe -s -o NUL -w "%{http_code}\n" -k --json '{"email":"lock-2@example.com","password":"Not-The-Password-1"}' "$using:base/api/auth/login" }`); then log in with the correct password; query `SELECT AccessFailedCount, LockoutEnd FROM auth.Users WHERE NormalizedEmail = 'LOCK-2@EXAMPLE.COM'` | All 10 calls return `401`; the correct password now returns `401` (identical body); `LockoutEnd` is set (the budget was spent before any password was verified, so no guess was lost to concurrent updates) |
| M7c | Parallel guesses cannot reach a correct password | Register `lock-3@example.com`; send 19 wrong-password logins and, after they were sent, 1 correct login, all at the same time (for example 19 + 1 requests in one `ForEach-Object -Parallel` with `-ThrottleLimit 20`, the correct password on the last index); then log in with the correct password again; count the console lines with EventId 1103 for that email | No `200` and no `500` in the burst (all `401`); the correct password right afterwards is `401` until the lockout ends; exactly one EventId 1103 line |
| M8 | Authentication pipeline | `GET /api/auth/me` without a header; with a token whose last characters were changed; with a token whose payload was edited; with an expired token (wait 16 minutes after a login); `POST /api/auth/logout` without a token; `GET /api/auth/me` with a valid token | `401` with the bare `WWW-Authenticate: Bearer` (no `error`/`error_description`: the reason is not disclosed) for no/invalid/expired tokens (problem body when no token is sent); logout without a token is `401` and the refresh token still works afterwards; a valid token gives `200` with `Cache-Control: no-store` |
| M9 | Refresh rotation, reuse, concurrency, logout | Log in (R1); refresh with R1 (R2); refresh with R1 again; refresh with R2. Log in again (R3) and send two refresh calls with R3 in parallel (`1..2 \| ForEach-Object -Parallel { ... }`). Log in (R5), log out with R5 and its access token, refresh with R5 | R1 reuse `401` and then R2 `401` (the chain is revoked; the console shows the warning event 1203); the parallel pair gives exactly one `200` and one `401`; after logout `204`, R5 refresh `401` |
| M10 | Request format and size | Register with `Content-Type: text/plain`; with `{not json`; with no body; with a 9 KB body (also chunked: `Transfer-Encoding: chunked`) | `415`, `400`, `400`, `413` (and `413` for the chunked body), all `application/problem+json` |
| M11 | Duplicate-registration race | Send 4 parallel registrations of one new email | Exactly one `201`, the others `409`; one row in `auth.Users` |
| M11b | Duplicate email, different case and spelling (sequential) | `$h = '{"email":"qa-dup@example.com","password":"Sunny-Meadow-42"}'`; register it (`201`); register `{"email":"QA-DUP@Example.COM", ...}`; register the full-width spelling `{"email":"ｑａ-ｄｕｐ@example.com", ...}`; query `SELECT COUNT(*) FROM auth.Users WHERE NormalizedEmail = 'QA-DUP@EXAMPLE.COM'` | First `201` with body `{ id, email: "qa-dup@example.com", roles: ["User"], createdAt }`; the second and third `409` with `application/problem+json` (`type` ends in `/problems/email-taken`, `detail` "An account with this email already exists."); the count is `1`; logging in with any of the three spellings reaches the same account |
| M12 | Logs contain no secrets | Redirect the console of M5-M11 to a file outside the repository; search it **case-insensitively** (`Select-String -CaseSensitive:$false`) for the test passwords, `eyJ`, `PRIVATE KEY`, `MII`, `Bearer`, a refresh token you used, and every email address you registered (the database may print them in upper case); delete the file afterwards | No matches; audit lines show the masked email, the user id and the client IP; EF parameter values appear as `?` |
| M17 | Full round trip register, login, me, refresh, logout | Register `rt@example.com` (`$r`); login (`$t`); `GET /api/auth/me` with `Authorization: Bearer <access_token>`; `POST /api/auth/refresh` with `{"refreshToken":"<refresh_token>"}`; `POST /api/auth/logout` with the **new** access token and `{"refreshToken":"<new refresh_token>"}`; `POST /api/auth/refresh` with that refresh token again; `GET /api/auth/me` with the access token again | Register `201` `{ id, email, roles: ["User"], createdAt }`, `Cache-Control: no-store`, no token; login `200` `{ access_token, token_type: "Bearer", expires_in: 900, refresh_token, refresh_token_expires_in }` (about 1209600), `Cache-Control: no-store`, taking at least 300 ms; me `200` `{ id, email: "rt@example.com", roles: ["User"], createdAt }` with the same `id` as the registration; refresh `200` same shape as login with both tokens different; logout `204` with no body; refresh with the logged-out token `401` `{ ..., "detail": "Invalid refresh token." }`; me `200` until the access token expires (at most 15 minutes) |
| M18 | Login timing floor | Register `tm-1@example.com`; send at least 12 logins each for (a) an unknown email, (b) `tm-1@example.com` with a wrong password (stay below 5 so the account is not locked: use 4, then repeat with fresh users `tm-2`, `tm-3`), (c) a locked account; time them (`Measure-Command { curl.exe ... }`); look for the 3103 warning in the console | The medians of the three outcomes differ by about 10 ms or less and all are at least 300 ms; no warning 3103 (if there is one, raise `Login:MinResponseDuration`) |
| M13 | Response headers | Inspect `/alive`, a login response and `/api/auth/me` | `X-Content-Type-Options`, `Referrer-Policy`, `X-Frame-Options` and the CSP on every response; `Cache-Control: no-store` on login, refresh and `me` |
| M14 | JWKS | `curl.exe -s -i -k $base/.well-known/jwks.json`; decode the header of a fresh access token in an offline tool | `200` anonymous, `Cache-Control: public, max-age=300`, keys with `kty, use, alg, kid, n, e` only, and the token's `kid` is listed |
| M15 | Restart keeps tokens valid | Log in; restart the service; `GET /api/auth/me` with the old access token (within 15 minutes) and refresh with the old refresh token | `200` and `200` |
| M16 | Repository, build and CI rules | `git grep -n -I -E "Password=\|AccountKey=\|SharedAccessKey\|eyJ[A-Za-z0-9_-]{10,}\."` and `git grep -n -I -E "MII[A-Za-z0-9+/]{40,}"`; `git grep -n -I "PRIVATE KEY" -- src README.md`; `git grep -n -I -i -E "dotnet user-secre[t]s" -- src tests README.md`; `git ls-files` shows no key or secrets files; add `string s = null;` to a source file and build; add `Version="1.0.0"` to a `PackageReference` and restore; make one test fail; push a throw-away branch with a formatting error, a warning or a failing test and open a draft PR; in Azure DevOps check the policies of `main` | No hits, except that the `PRIVATE KEY` search finds only the PEM label name in code and in this document (never a base64 key body) and the user-secrets search finds nothing; no key files tracked; the build fails with `CS8600`; restore fails with `NU1008`; `dotnet test` exits non-zero; the pipeline fails at the matching step; `main` requires a pull request and the build validation |
| M19 | Key rotation and vault happy path (human, once per rotation; needs the old build with the old key still available) | 1. On the old build register `rot-1@example.com`, log in, keep the access token in `$old`, note the old `kid` from `GET /.well-known/jwks.json`, stop Auth (steps 2 to 6 within 15 minutes of that login). 2. Generate the new key into the vault (variant A or B above). 3. Check out the new build and start Auth in Development: the console shows event 2201 with both key names, `/health` is `200`. 4. `GET /.well-known/jwks.json`; log in as `rot-1@example.com`; decode the new token header offline (base64url). 5. `GET /api/auth/me` with `$old` (decode its payload first: `exp` is still in the future). 6. Stop Auth; check that `Jwt:AdditionalPublicKeysPem` is empty in every appsettings file and in the environment. 7. Delete the old local secrets folder (Windows `%APPDATA%\Microsoft\UserSecrets\aianimalfind-auth-api\`, Linux and macOS `~/.microsoft/usersecrets/aianimalfind-auth-api/`) and check that it is gone | Step 4: exactly one key in the JWKS, its `kid` differs from the old `kid`, login `200`, the token's `kid` equals the JWKS `kid`; step 5: `401` (unknown key, not expiry); step 6: empty; step 7: the folder is gone (it held the exposed old key) |
| M5b | Google sign-in migration (add-on to M5) | After the first start of the Google-enabled build: `SELECT MigrationId FROM auth.__EFMigrationsHistory`; `SELECT name, is_unique FROM sys.indexes WHERE object_id = OBJECT_ID('auth.UserLogins')`; `SELECT COL_LENGTH('auth.RefreshSessions', 'StampHash')`; `SELECT COUNT(*) FROM auth.GoogleSignInRedemptions` | Two migrations, the second ending in `_GoogleSignInAndSessionStamp`; a unique index `UX_UserLogins_UserId_LoginProvider`; `32`; `0` (before the first Google sign-in) |
| M20 | First Google sign-in of a new user (human: the Google clicks) | Google sign-in is enabled with your client ID. Open `https://localhost:7101/dev/google-signin` in a browser, sign in with the **second** test account (it has no account here yet). Then `GET /api/auth/me` with the access token, refresh, log out | `200` with `access_token`, `token_type: "Bearer"`, `expires_in: 900`, `refresh_token`; the decoded access token (offline tool) has `role` exactly `User`; `me` `200` with that email and `roles: ["User"]`; refresh `200`; logout `204`; the console has audit EventId 1402 with a masked email |
| M21a | Linking a password account | `POST /api/auth/register` with your **own Gmail** address and a password; `POST /api/auth/login` (keep the refresh token `R1`); then sign in with Google on the test page using the same Google account | Google sign-in `200` for the **same user id** as the registration, roles `["User"]`; refresh with `R1` is `401`; password login of that email is the generic `401` "Invalid email or password."; the console has audit EventId 1403 with `PasswordRemoved=True` and `SessionsRevoked=1` |
| M24 | Missing client ID fails closed; switch off | (a) Start with `--Authentication:Google:Enabled=true --Authentication:Google:ClientId=`. (b) Start with `--Authentication:Google:Enabled=false`; `POST /api/auth/google` with any JSON body, `GET /dev/google-signin`, and one password login of an existing password account | (a) Exit code 1 with one line naming `Authentication:Google:ClientId` and no value, before any database call. (b) Auth starts without Google values; both Google URLs `404` `application/problem+json` with a `traceId`; the password login `200` |
| M25 | Replay of a Google proof | On the test page sign in with Google, then press "Send the same request again" within 5 minutes; then sign in again normally | The repeated request is `401` "Google sign-in failed."; the console has audit EventId 1404 with `Reason=Replay`; the new sign-in is `200` with the same user id (EventId 1401) |
| M21b | First Admin through the bootstrap (human: the Google clicks; the address is typed by the owner into the shell, never into a file or a chat) | After M21a (the owner's account is linked): `$env:RoleManagement__BootstrapAdminEmail = "<owner Gmail>"` in the shell that runs Auth, start Auth, sign in with Google on the test page with the owner account | The start logs event 2301 `Bootstrap admin email configured: o***@gmail.com`; the sign-in is `200` and the decoded access token has `role` `User` and `Admin`; audit EventId 1505 with the masked email. Close the shell afterwards |
| M22 | Lookup, grant, revoke (Scalar with the owner's access token) | `GET /api/auth/users?email=<first 3 characters of the second account>`; `GET /api/auth/users` (no filter); `POST /api/auth/users/<second id>/roles` `{"role":"Moderator"}` (the second account must have a proven e-mail: verified with our link, or a Google sign-in; ADR-0041); the second account refreshes; `DELETE /api/auth/users/<second id>/roles/Moderator`; the second account refreshes again. Optional: send the lookup 31 times within a minute with the same token | Lookup `200` with a page of `{ id, email, roles, staffEligibility, signInMethods, createdAt }` and no hash, stamp, lockout or token member; the unfiltered lookup `200` and audit 1507 `FilterKind=None`; grant `200` `{ id, roles: ["User","Moderator"] }` (audit 1501); the refreshed token has `Moderator`; revoke `200` `{ roles: ["User"] }` (audit 1502 with `SessionsRevoked`); the second refresh is `401`; the 31st lookup is `429` with `Retry-After` while the second account (another caller) is not throttled |
| M22b | Staff roles are refused to non-Admins and to non-eligible accounts | The second account (a plain User) signs in with Google again and calls `GET /api/auth/users` and `POST /api/auth/users/<owner id>/roles` `{"role":"Admin"}`; the owner grants `Moderator` to a password account that never verified its e-mail | Both calls of the User `403` (audit 1504, the owner's roles unchanged); the grant to the password-only account is `409` "The user's email address is not proven: ..." (audit 1503 `Reason=NotEligible Eligibility=EmailNotVerified`) |
| M23 | The last Admin cannot be removed | The owner is the only Admin: `DELETE /api/auth/users/<owner id>/roles/Admin` with the owner's token | `409` "The last Admin cannot be removed."; audit 1503 `LastAdmin`; the owner is still Admin and their refresh token still works |
| M26 | The bootstrap email in a file stops the start (offline, no Azure call) | Temporarily add `"RoleManagement": { "BootstrapAdminEmail": "x@example.com" }` to `appsettings.Development.json` (a fake address), run `dotnet run --project src/Services/Auth/Auth.Api --launch-profile https`, then restore the file (`git restore src/Services/Auth/Auth.Api/appsettings.Development.json`) | Exit code 1 within a second with one line `Auth.Api start-up failed: Configuration 'RoleManagement:BootstrapAdminEmail' must be set only by an environment variable ... but it is set in the file 'appsettings.Development.json'. Remove it there.`; the address is not printed; no vault or database call is made (no event 2201) |

Run M5b, M20, M21a, M24 and M25 together in **one short session** against the Azure SQL development database and only when
really needed (the free allowance is limited); stop Auth.Api afterwards so the serverless database can pause. The role checks M21b, M22,
M22b and M23 belong to the second short session (after the migration `RecordGoogleEmailAuthority` is applied, which happens at the first
Development start). M26 needs no session. Search the captured console output (kept outside the repository, deleted afterwards)
for `eyJ`, `nonceVerifier`, `idToken` and your full email address: there must be no match (emails appear only masked,
`a***@gmail.com`).

**Note on M2 (`/health` in a local Production run).** In `Development` the first SQL connection (Microsoft Entra token and,
after a pause, the serverless resume) happens during start-up because migrations are applied there. In `Production` nothing
applies migrations at start-up, so the first connection is made by the `/health` probe itself, and on a developer machine
the first token acquisition can take longer than the 5 s probe timeout: `/health` may then stay `503 Unhealthy` even though
the database is reachable. That is expected for a local Production run and not a defect of the vault set-up. Hosting
follow-up (backlog): verify `/health` `200` in Azure with a managed identity and consider a warm-up call at start-up or a
longer timeout for the first probe.

## Continuous integration

`azure-pipelines.yml` runs on pushes to `main` and, through the branch-policy build validation, on every pull request
to `main`: restore in locked mode (`packages.lock.json` must be current), build with `-warnaserror`,
`dotnet format --verify-no-changes`, unit tests (results and coverage published) and a vulnerable-package check
(`tools/ci/check-vulnerable-packages.ps1`, which reads the JSON output of `dotnet list package` and fails on any
vulnerability, any reported problem or unreadable output). It runs on the Microsoft-hosted `ubuntu-latest` pool. The
CI stage needs no service connection, secret or Azure resource (the migration tool is only built and run offline there). It also compiles every Bicep template and
parameter file offline (`az bicep build`, dummy values, no sign-in).

## Continuous deployment

After the images are published, more stages can migrate the databases and deploy the images, and the AiAnalysis Function App with them (`azure-pipelines.yml`,
`tools/cd/`, ADR-0033, ADR-0035, FEAT-023). They
are compiled in only when the variable `ContinuousDeployment` is `'true'`. **It is `'true'` since INFRA-013** (applied
26 November 2026: the two extra identities, the service connections, the environment `aianimalfind-dev` and the
variable groups). Setting it back to `'false'` turns the four stages off again (CI and image publishing only).

What runs on `main` (never on a pull request):

- **Changes** reads the merge. A change under `src/` **except `src/Services/AiAnalysis/`**, or in `Directory.Packages.props`,
  `Directory.Build.props`, `global.json` or `NuGet.config`, means "deploy the four apps". A change under
  `src/Services/AiAnalysis/` or `src/BuildingBlocks/Contracts/`, or in those four root files, means "deploy the function
  app" (`tests/`, `docs/`, `infra/`, `tools/` and `azure-pipelines.yml` are inputs of neither). A change under `infra/`
  means "plan the infrastructure"; a docs-only merge ends with "Deploy skipped: no application change". When only the apps
  change, the summary says "Function deploy skipped: no function change".
- **PackageFunction** (stage `Images`, no service connection, no secret) publishes the AiAnalysis Function App once per
  `main` run, writes the marker `aianimalfind-build.json` (build id and commit) into it, zips it and publishes the
  artifact `function-package` (`function.zip` plus `function.json` with the SHA-256 and the MD5). Deploy, redeploy and
  rollback only ever upload an existing zip.
- **InfraPlan** (read-only identity) runs `az deployment sub what-if` and publishes it as the artifact `infra-whatif`.
  Every delete and every change to a role, role assignment, federated credential or lock is shown as a warning.
- **InfraApply** waits for a human approval on the service connection, runs what-if again, stops if the change set
  differs from the plan, applies `infra/main.bicep`, then checks the four apps. Every pull request that touches `infra/`
  also changes `infra/change-request.txt` (one line, `INFRA-nnn`): the approval text names that request.
- **Deploy** updates the image of the four apps in two tiers (Auth and Main, then the gateway and Web) and checks each
  revision (and `/alive` of the gateway and Web) for up to 10 minutes. If anything fails or the run is cancelled, the
  Rollback** job puts every app back on its previous image. Only the image is changed; everything else stays in Bicep.
  **After the apps are green, the same run deploys the function app** (`tools/cd/Deploy-FunctionApp.ps1`, one-deploy
  with the Entra token of the rollout identity; no publish profile, no key, no app setting is written). It first reads
  the active package from the container `deploymentpackage` and keeps it as the rollback point, skips when the build is
  already live or a newer one is, uploads `function.zip`, then waits up to 10 minutes until the new package is the active
  one, the host runs without errors, `ListingStateTrigger` and `DailyMaintenance` are listed and enabled, and the deployed
  package is the one that was built. A read-only check (`Test-EventGridSubscription.ps1`, plan identity) then confirms the
  Event Grid subscription is `Succeeded`, a WebHook to that function app and filtered to `listing-state`. If the function
  step fails, **everything goes back as one release**: the Rollback job restores the previous function package first, then
  the four apps (even if the function rollback failed, and only if the apps were changed), re-checks Event Grid and names the
  outcome (`ROLLED BACK`, `ROLLBACK FAILED - manual action needed` or `ROLLBACK INCOMPLETE - manual action needed`).
- **Redeploy by hand:** run the pipeline manually with `redeployTag` set to a build id (digits only) to put all four
  apps on that tag, for example to go back to an earlier release. `forceInfra` plans and applies the infrastructure
  without an `infra/` change.
- **Redeploy the function by hand:** run the pipeline manually with `redeployFunctionBuild` set to the run id (digits
  only) of a `main` run that published `function-package`. Only the function app is deployed (the apps are not touched);
  an older build than the live one is allowed because a human asked for it. `redeployTag` alone leaves the function
  alone; both together deploy both under one joint rollback.
- **First function deploy (once):** after INFRA-016 is applied, start a manual run with `redeployFunctionBuild` = the
  latest `main` run id. The package that is live then was published by hand and has no marker: it is kept as the rollback
  point (`manual-baseline`), and the run is the first pipeline deploy of the function code. Checks that need Azure
  (M1-M4) are listed in the FEAT-023 implementation notes and in `docs/infra/subscription-migration-runbook.md`.

### Database migrations in the pipeline (FEAT-024, ADR-0036)

The pipeline applies the EF Core migrations of the three databases (`auth`, `main`, `ai`) **before** the apps and the function that need them. A small tool
(`tools/AIAnimalFind.Migrator`, run by `tools/cd/Invoke-Migrator.ps1`) does the work; nothing else in the pipeline touches a database.

- **CI (every build, pull requests too, no Azure):** the tool is published as the artifact `schema`. `inspect` fails the build when the model changed without a
  migration (`model change without a migration in <db>`) and writes the verdict of every migration plus the review SQL; `report` prints, for the migrations
  this change adds, `main: 1 new - AddFoo - expand-only` or `- destructive: DropColumn main.Listings.Foo` (a warning says it will stop at the gate after merge),
  or `no new migrations`.
- **SchemaPlan (main only, read only):** runs in parallel with the image publishing for the databases the run deploys: `auth` and `main` when the apps roll
  out, `ai` when the function deploys (so the `ai` database stays asleep on app-only merges). It reads each history table, waits up to 5 minutes for a paused
  serverless database, and publishes `schema-plan` (the plan and the exact SQL of what is pending, `pending-<db>.sql`).
- **SchemaApproval (main only, only when a destructive migration is pending):** the run waits on the environment `aianimalfind-dev-schema` for the maintainer's
  Approve. Read `pending-<db>.sql` and the run summary first. **Approve only if the current and the previous app revision no longer use the dropped, renamed or
  narrowed object**: an app rollback cannot bring it back. Rejecting stops the run before anything is applied.
- **Step 0 of the Rollout job:** applies the pending migrations database by database (`auth`, `main`, `ai`), checks that every migration is in the history
  afterwards, and writes `migration-record.json`. The tool refuses a destructive migration unless it was in the plan, the stage graph passed `APPROVED=True`
  **and** the run timeline shows the approval. A failed migration stops the run before any app or function is touched; the red step names the database and the
  migration. A redeploy by hand (`redeployTag`, `redeployFunctionBuild`) never moves the schema.
- **What is "destructive":** an allow-list decides what is expand (new tables, columns, indexes, constraints, widening a column). Everything else is destructive:
  drops (an index, foreign key or check constraint that the same migration re-creates under the same name is expand), renames of tables and columns, narrowing, data changes, raw SQL that is not a plain view/index/spatial index (every trigger goes to the gate), and any operation the tool does not know.
- **Identity:** the tool signs in as the migrator identity (`sc-aianimalfind-dev-migrate`, workload identity federation, no secret) with the Azure CLI token. In each
  database that identity is a contained user in `db_ddladmin`, `db_datareader` and `db_datawriter` (plus `UNMASK` and `ALTER ANY MASK` in `auth` and `main`),
  created by `db/security/add-migrator.sql` (run only after the identity's federated credential and ReadOnly lock exist). It is not a server admin and has no GRANT or ALTER ROLE right; it is denied database DDL triggers, and `verify-migrator.sql` fails on a DDL trigger or an EXECUTE AS module. The custom Azure role `AIAnimalFind SQL Status Reader` (two read actions, resource-group scope) is kept on purpose: the Azure CLI sign-in of a workload-identity connection needs at least one role in the subscription to select it; the tool itself makes no Azure call. Any change to this stage or to the identity's roles goes through an INFRA
  request (`infra/pipeline-access.bicep`, applied by a human) or a reviewed pull request, never a portal edit.

**Expand / contract rule (the app rollback does not roll the schema back):**

1. *Expand* release: add tables, nullable columns (or columns with a default) and indexes. The previous app revision must keep working on the new schema.
2. Deploy the app that uses the new shape and stop using the old object (keep it mapped).
3. *Contract* release (later, separate pull request): drop, rename or narrow. It is classified destructive and stops at the gate. Approve only if the current **and**
   the previous revision no longer use the object.
4. Data moves (`UpdateData`, raw `UPDATE`) are always gated; backfills outside migrations are out of scope.
5. An app rollback never undoes a migration (the Rollback summary says `Schema: not rolled back; applied in this run: <ids>`). Bad data: restore the database to a
   point in time by hand (runbook), then a normal run applies what is pending again.

**Break-glass (the tool is down, or the first build-up of an empty database):** run the migration from your own shell with the design-time factory, never with the
vault: `dotnet ef database update --project <X>.Infrastructure --startup-project <X>.Api --connection "<Entra-only connection string>"`
(`Authentication=Active Directory Default`, no password; for `ai` the startup project is `AiAnalysis.Functions`). On a new subscription the whole history is
pending and several old migrations are destructive, so prefer break-glass for that first build-up and let the pipeline handle later migrations
(`docs/infra/subscription-migration-runbook.md`). `plan` and `apply` refuse to run outside Azure Pipelines (`TF_BUILD`).

Running Bicep by hand needs the tag the apps run now, otherwise the apps would be reset:

```powershell
$env:AAF_IMAGE_TAG = (pwsh tools/cd/Get-LiveImageTag.ps1 -ResourceGroup <resource group> -AcrName <registry> -NameSuffix dev-sdc2)
```

`AAF_IMAGE_TAG=placeholder` is only for the first bootstrap run and for compiling.

## Branch policy on `main`

`main` is protected by a branch policy configured in Azure DevOps (not in this repository): changes arrive only
through a pull request, and the CI pipeline above is a required build. Never push to `main` directly.
