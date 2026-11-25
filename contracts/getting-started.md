# Getting started with the AIAnimalFind API

AIAnimalFind helps people find lost pets: owners publish a **Lost** listing, finders publish a **Found** listing, and the
platform suggests possible matches (an exact microchip match first, then suggestions of the AI analysis). This guide gets
you from zero to your first authenticated API call. The step-by-step integration tutorial is in
[tutorial-first-listing.md](tutorial-first-listing.md).

## 1. What you can use

| Document | What it is |
|---|---|
| [reference/auth.html](reference/auth.html), [reference/main.html](reference/main.html) | The API reference (Redoc). Open the files in a browser; no server and no internet connection is needed |
| [openapi/auth.v1.json](openapi/auth.v1.json), [openapi/main.v1.json](openapi/main.v1.json) | The OpenAPI 3.0 specifications (the same documents as YAML: `openapi/*.v1.yaml`). Import them into Postman, Insomnia or a client generator |
| [asyncapi/ai-documents.v1.yaml](asyncapi/ai-documents.v1.yaml) | The asynchronous contract between the Main service and the AI analysis (not needed by client applications) |
| `/scalar` on a running service | The interactive reference ("Try it") of each service, in the Development environment |

The two HTTP APIs:

| API | What it covers |
|---|---|
| **Auth** | Accounts: register, sign in with a password or Google, tokens, the current user, e-mail verification, deleting the account, roles (Admin) |
| **Main** | Listings: publish with photos, search, read, edit, close, reopen, delete; possible matches; reports; contact requests; moderation (staff) |

## 2. Base URL

Client applications call **one** address, the API gateway. It routes `/api/auth/**` to Auth and the other `/api/**` paths to
Main, checks the access token and applies rate limits.

| Environment | Base URL |
|---|---|
| Local development | `https://localhost:7401` |
| Azure (dev, since 25 November 2026) | `https://ca-aianimalfind-gw-dev-sdc2.thankfulflower-5e63d238.swedencentral.azurecontainerapps.io` |

The paths in the reference are the same behind the gateway (for example `POST /api/auth/login`, `GET /api/listings`). The
`servers` entry in each OpenAPI file is the address of the service itself (`https://localhost:7101` for Auth,
`https://localhost:7301` for Main), which is what the interactive reference of a running service uses.

In Azure, Auth and Main have no public address: only the gateway (and the Web site) can be reached from the internet, so
the interactive reference (`/scalar`, `/openapi/v1.json`) is not published there; use the files in `reference/`. The Azure
address changes when the project moves to another subscription. The apps and the serverless databases sleep when idle:
the first request after a pause can take 1-2 minutes or answer `503` while they wake up; retry after a short wait. The
certificate in Azure is a public one, so `-k` is not needed there.

Locally the services use the ASP.NET Core development certificate. Trust it once with `dotnet dev-certs https --trust`, or
pass `-k` to `curl` as the tutorial does.

## 3. Run the system locally

Prerequisites: the .NET SDK 10.0.403 or a later 10.0.4xx patch; **SQL Server LocalDB** for Auth (a local Auth.Api runs on
LocalDB and creates its database on first start); and for the full system the development resources in Azure that the
services read at start: Key Vault for the secrets (JWT signing key and others) and, for Main, the Azure SQL database and Blob
Storage - all through `az login`. Auth does not use `az login` for its database. See the repository `README.md`, sections
"Run Auth.Api locally", "API gateway" and "Running Web locally". Start, each in its own terminal:

```
dotnet run --project src/Services/Auth/Auth.Api --launch-profile https
dotnet run --project src/Services/Main/Main.Api --launch-profile https
dotnet run --project src/Gateway/Gateway.Api --launch-profile https
```

Check that they are up: `curl -k https://localhost:7401/health` answers `Healthy`.

You do not need a running system to read the reference: the files in `reference/` open from disk.

## 4. Authentication in three steps

1. **Create an account:** `POST /api/auth/register` with `{"email": "...", "password": "..."}`.
   The password needs 10 to 128 characters with at least one letter and one digit, and must differ from the e-mail
   address. The answer is `201` and a verification e-mail is sent.
2. **Sign in:** `POST /api/auth/login` with the same body. The answer holds the tokens:

   ```json
   {
     "access_token": "<JWT access token>",
     "token_type": "Bearer",
     "expires_in": 900,
     "refresh_token": "<refresh token, single use>",
     "refresh_token_expires_in": 1209600
   }
   ```

3. **Call the API** with the header `Authorization: Bearer <access_token>`.

The access token is valid for 15 minutes. Before it runs out, call `POST /api/auth/refresh` with
`{"refreshToken": "<refresh_token>"}`: you get a new pair, and the refresh token you sent **cannot be used again** (a second
use answers `401` and ends the session). Keep refresh tokens out of browsers and logs. `POST /api/auth/logout` ends the
session.

Every operation in the reference states whether it needs a token. Reading and searching listings is open to everyone; publishing,
editing, "My listings", matches and contact requests need a signed-in user; moderation needs the Moderator or Admin role.
Sending or accepting a contact request also needs a verified e-mail address.

## 5. Conventions

| Topic | Rule |
|---|---|
| Format | JSON in and out, `camelCase` members. Publishing and editing a listing uses `multipart/form-data` (fields plus up to 5 photos, JPEG, PNG or WebP, at most 5 MB each) |
| Ids | GUIDs, for example `efe48ed3-d78d-44a4-e0bd-08df49923e17` |
| Dates | `occurredOn` is a date (`2026-11-20`); timestamps are ISO 8601 with offset (`2026-11-23T18:51:10.52+00:00`) |
| Missing values | Optional members that have no value are left out of the answer, not sent as `null` |
| Paging | `page` (from 1) and `pageSize` (1-50); the answer has `items`, `page`, `pageSize` and `total` |
| Concurrent edits | Editing a listing sends its `version`; if somebody changed it in between, the answer is `409` and you reload |
| Location privacy | Public answers carry only an approximate point (about 300 m); the exact point is shown to the author and to staff |
| Caching | Answers are `Cache-Control: no-store` except public listing photos |

## 6. Errors

Every error is an RFC 9457 **problem** (`application/problem+json`):

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "species": ["species.required"], "latitude": ["latitude.required"] },
  "traceId": "00-46df2bdb9d2dc5bb815af1d643af064c-eff1da2520565c7e-03"
}
```

| Status | Meaning | What to do |
|---|---|---|
| `400` | Invalid input; `errors` names each field with one or more codes | Fix the fields and retry |
| `401` | No token, or an invalid or expired token | Refresh the token or sign in again |
| `403` | Signed in, but the role does not allow it (staff routes) | Do not retry |
| `404` | Not found, **or not yours**: other users' private resources answer exactly like missing ones | Do not retry |
| `409` | Conflict (stale `version`, listing not editable, a limit reached); `type` ends with a code such as `https://aianimalfind.dev/problems/active-listing-limit` | Reload or wait |
| `413`, `415` | Body too large, or wrong content type | Send a smaller or correct body |
| `429` | Rate limit; `Retry-After` gives the seconds to wait | Wait, then retry |
| `502`, `503`, `504` | A service is unavailable; `Retry-After` when known | Retry later |

Each operation in the reference lists its own error answers with an example of each. The `traceId` is the W3C trace id of the
request; quote it when you report a problem, it identifies the request in the logs of every service it passed.

## 7. Rate limits

The gateway allows 300 requests per minute per client address on `/api/auth/**` and 1,200 on the other routes; the services
add finer limits per operation (for example sign-in attempts, publishing with photos, contact requests). Over a limit the answer
is `429` with `Retry-After`.

## 8. Next step

Follow [tutorial-first-listing.md](tutorial-first-listing.md): it publishes a Lost listing with a photo, finds it, reads its
possible matches, refreshes the token and closes the listing, with the exact requests and answers.
