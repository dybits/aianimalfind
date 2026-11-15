# Service contracts

The contracts of the services as files, so they can be read without running anything.

| File | Contract | Kind |
|---|---|---|
| [openapi/auth.v1.json](openapi/auth.v1.json) | HTTP API of the Auth service: accounts, sign-in, tokens, roles, account deletion | OpenAPI 3.0 |
| [openapi/main.v1.json](openapi/main.v1.json) | HTTP API of the Main service: listings, photos, search, reports, moderation, contact requests | OpenAPI 3.0 |
| [asyncapi/ai-documents.v1.yaml](asyncapi/ai-documents.v1.yaml) | Documents exchanged between Main and AiAnalysis through Blob Storage and Event Grid | AsyncAPI 3.0 |

## Who calls what

| Caller | Callee | How | Contract |
|---|---|---|---|
| Web | Auth, Main | HTTPS through the API gateway (`/api/auth/**`, `/api/listings/**`, `/api/my/**`, `/api/contact-requests/**`, `/api/moderation/**`) | the two OpenAPI files |
| Main | Auth | HTTPS, direct: the signing keys (`/.well-known/jwks.json`) and the live role check (`GET /api/auth/me`) | `auth.v1.json` |
| Auth | Main | HTTPS, direct, with a service token: `POST /internal/users/{userId}/erasure` | described below (not in the public document) |
| Main | AiAnalysis | A JSON document in Blob Storage, announced by Event Grid | `ai-documents.v1.yaml` |
| AiAnalysis | Main | A JSON document in Blob Storage | `ai-documents.v1.yaml` |

The gateway adds no path of its own and changes none: a route of a service has the same path behind the gateway. What the
gateway adds is described in the README of the repository, section "API gateway": the routes it lets through, the
authorization policy of each, the rate limits, and its own answers (`401`, `403`, `429`, `502`, `503`, `504`).

## The OpenAPI files

They are the documents the services generate themselves at `/openapi/v1.json` (Development only, next to the Scalar
reference at `/scalar`). Every operation has a summary, a description, request and response examples and its error
answers. `servers` holds the local development address.

To refresh them after an endpoint changed, start Auth and Main locally and run:

```
pwsh contracts/update-openapi.ps1
```

## The internal route

`POST /internal/users/{userId}/erasure` on Main is called by Auth only, after an account was deleted; Main then erases
what it holds about that user. It is left out of `main.v1.json` on purpose, because no client may call it and the
gateway does not route it. Authorization: an access token signed by Auth with the audience
`aianimalfind-main-internal`, the subject `service:auth` and the scope `users.erase`; a user token is refused. The
call is idempotent, and Auth repeats it with a growing delay until Main confirms.

## The AsyncAPI file

It is written by hand from the C# contracts in `src/BuildingBlocks/Contracts/Ai` (`ListingStateV1`,
`ListingMatchesV1`). A unit test (`AsyncApiContractTests`) fails when a member of those records is missing from the file.

Not in the file, on purpose: `ListingErasedV1` (`src/BuildingBlocks/Contracts/Listings`) is recorded in the outbox of
Main when an account is erased, but nothing consumes it yet, so it is not an interface between services today.
