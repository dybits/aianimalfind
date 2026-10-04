# AIAnimalFind

AI-powered platform for lost and found pets. Users publish lost and found listings; an AI service matches them.
This repository currently contains the solution foundation and the first service skeleton, **Auth.Api**.

## Prerequisites

- .NET SDK as pinned in `global.json` (`10.0.401`, newer feature bands are accepted).
- Azure CLI (`az`) - only to run Auth.Api against the Azure SQL development database.
- No Docker is needed: the test suite consists of unit tests only (see [Testing](#testing)).

## Build, test, format

```powershell
dotnet restore AIAnimalFind.slnx
dotnet build AIAnimalFind.slnx -warnaserror
dotnet test AIAnimalFind.slnx
dotnet format AIAnimalFind.slnx --verify-no-changes
```

Warnings are errors, package versions are centralised in `Directory.Packages.props` (an inline `Version` on a
`PackageReference` fails restore with NU1008), and style rules live in `.editorconfig`.

## Run Auth.Api locally

Auth.Api needs one setting, stored in user-secrets (never in a committed file):

| User-secret key | Meaning |
|---|---|
| `ConnectionStrings:AuthDb` | Connection string of the Auth database |

```powershell
dotnet user-secrets set "ConnectionStrings:AuthDb" "<value>" --project src/Services/Auth/Auth.Api
```

The development database is an Azure SQL database with Microsoft Entra-only authentication (no SQL passwords). The
value has this shape (replace the placeholder with the server name you were given):

```text
Server=tcp:<server-fqdn>,1433;Database=auth;Authentication=Active Directory Default;Encrypt=Strict;Connect Timeout=60;
```

Sign in with the Azure identity that is the database administrator and, if you have several tenants, pin the tenant:

```powershell
az login --tenant <tenant-id>
$env:AZURE_TENANT_ID = "<tenant-id>"
```

Start the service:

```powershell
dotnet run --project src/Services/Auth/Auth.Api --launch-profile https
```

Logs are written to the console as JSON. If `ConnectionStrings:AuthDb` is missing, start-up fails with a message that
names the key (never a value).

| URL | Purpose |
|---|---|
| `https://localhost:7101/health` | Readiness: `200 Healthy` when the database is reachable, `503 Unhealthy` otherwise |
| `https://localhost:7101/alive` | Liveness: always `200 Healthy` while the process runs |
| `https://localhost:7101/scalar` | Scalar API reference (**Development only**) |
| `https://localhost:7101/openapi/v1.json` | OpenAPI 3.0 document (**Development only**) |

In every other environment the OpenAPI document and Scalar are not mapped and return `404`.

### Serverless database notes

- The development database auto-pauses when idle. The first request after a pause can take up to about a minute
  while it resumes; `/health` may report `503` until then. Connections retry automatically.
- The free monthly allowance is limited. Stop Auth.Api and close SQL tools when you are done, so the database can pause.

## Testing

**Policy: unit tests only.** The suite (`tests/Auth.UnitTests`, xUnit v3, Shouldly, Moq) runs without Docker, a
database, Azure or user-secrets. There are no integration or end-to-end tests. Behaviour that needs a running host or
a real database is verified manually with the checks below. The complete manual checklist for the authentication
endpoints follows with the register/login pull request.

Manual checks for the current foundation (run `dotnet run --project src/Services/Auth/Auth.Api --launch-profile https`;
for the `Production` rows set `ASPNETCORE_ENVIRONMENT=Production` and use `--no-launch-profile`):

| # | Check | Expected result |
|---|---|---|
| 1 | `GET /health` with the database reachable | `200`, body `Healthy` (plain text) |
| 2 | `GET /health` with the database unreachable (for example a wrong server name) | `503`, body `Unhealthy`, no exception or connection details |
| 3 | `GET /alive` | `200`, body `Healthy`, also while the database is unreachable |
| 4 | `GET /scalar` and `/openapi/v1.json` in `Development` | Scalar UI loads without browser console errors; the document starts with `"openapi": "3.0` and has title `Auth.Api` |
| 5 | `GET /scalar` and `/openapi/v1.json` in `Production` | `404` |
| 6 | Start without `ConnectionStrings:AuthDb` | Start-up fails with a message that names `ConnectionStrings:AuthDb` and shows no value |
| 7 | `GET /does-not-exist` | `404`, `Content-Type: application/problem+json`, body has `traceId` and no stack trace |
| 8 | Any response (inspect the headers) | `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'` (the policy is omitted only for `/scalar` in `Development`) |
| 9 | Any response over HTTPS in `Production` | `Strict-Transport-Security` header present (ASP.NET Core never sends it for `localhost`; check with another host name) |

## Continuous integration

`azure-pipelines.yml` runs on pushes to `main` and, through the branch-policy build validation, on every pull request
to `main`: restore, build with
`-warnaserror`, `dotnet format --verify-no-changes`, unit tests (results and coverage published) and a check for
vulnerable NuGet packages. It runs on the Microsoft-hosted `ubuntu-latest` pool. The
pipeline needs no service connection, secret or Azure resource.

## Branch policy on `main`

`main` is protected by a branch policy configured in Azure DevOps (not in this repository): changes arrive only
through a pull request, and the CI pipeline above is a required build. Never push to `main` directly.
