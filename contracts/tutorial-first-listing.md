# Tutorial: publish a Lost listing and follow it to the end

This tutorial walks through a complete integration with the AIAnimalFind API: create an account, sign in, publish a Lost
listing with a photo, find it in the search, read its possible matches, keep the session alive and close the listing when the
pet is home. Every request below was run against a local system through the API gateway; the answers are the real ones,
shortened where marked with `…`. Two exceptions: tokens are shortened, and the matches in step 5 are the documented example,
because the AI analysis needs the Claude API key, which is not set yet (the list is empty locally and in Azure).

On 25 November 2026 every step (1-7 and the failure example) was run again through the gateway in Azure (getting-started,
section 2) with the same status codes and fields. There, use `GATEWAY=` the Azure address and drop `-k`.

Read [getting-started.md](getting-started.md) first for the base URL, tokens and error format.

**You need:** `curl` (Git Bash, macOS, Linux or Windows 10+), the system running locally (getting-started, section 3), and a
small photo of a pet (JPEG, PNG or WebP, at most 5 MB). `-k` accepts the local development certificate.

```bash
GATEWAY=https://localhost:7401
```

## Step 1 - Create an account

```bash
curl -k -X POST $GATEWAY/api/auth/register \
  -H "Content-Type: application/json" \
  -d '{"email":"anna.k@example.com","password":"Sunny-Meadow-42"}'
```

`201 Created`:

```json
{
  "id": "b1650a5b-2835-4dcb-2382-08df4992b316",
  "email": "anna.k@example.com",
  "roles": ["User"],
  "createdAt": "2026-11-23T18:50:52.7059206+00:00",
  "verificationEmail": "Sent"
}
```

The account can publish listings at once. Confirming the e-mail (the link in the verification e-mail opens
`POST /api/auth/email-verification/confirm`) is needed later for contact requests.

| If you get | It means |
|---|---|
| `400` with `errors.password` | The password breaks the rules (10-128 characters, a letter and a digit, not the e-mail) |
| `409` | An account with this e-mail exists: sign in instead |
| `429` | Too many registrations from your address: wait `Retry-After` seconds |

## Step 2 - Sign in and keep the tokens

```bash
curl -k -X POST $GATEWAY/api/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"anna.k@example.com","password":"Sunny-Meadow-42"}'
```

`200 OK`:

```json
{
  "access_token": "eyJhbGciOiJSUzI1NiIsImtpZCI6…",
  "token_type": "Bearer",
  "expires_in": 900,
  "refresh_token": "kJ3n…",
  "refresh_token_expires_in": 1209600
}
```

Put both tokens in variables (with `jq`: `ACCESS=$(… | jq -r .access_token)`; or copy them by hand):

```bash
ACCESS="<access_token>"
REFRESH="<refresh_token>"
```

Check that the token works:

```bash
curl -k $GATEWAY/api/auth/me -H "Authorization: Bearer $ACCESS"
```

```json
{ "id": "b1650a5b-…", "email": "anna.k@example.com", "roles": ["User"], "createdAt": "2026-11-23T18:50:52…", "emailVerified": false }
```

A wrong password and an unknown e-mail both answer `401` with the same body, so nobody can test which addresses have an
account. After several failures in a row the account is locked for a while.

## Step 3 - Publish a Lost listing with a photo

Publishing is a `multipart/form-data` request: the listing fields plus one to five `photos` parts.

```bash
curl -k -X POST $GATEWAY/api/listings \
  -H "Authorization: Bearer $ACCESS" \
  -F type=Lost -F species=Dog -F occurredOn=2026-11-20 \
  -F "areaText=Vilnius, Old Town" -F latitude=54.6812 -F longitude=25.2870 -F radiusMetres=500 \
  -F "description=Brown terrier, red collar, limps on the left front leg." \
  -F size=Small -F collar=Yes \
  -F "photos=@dog.jpg;type=image/jpeg"
```

`201 Created`, the author's view of the new listing (`Location` header: `/api/listings/{id}`):

```json
{
  "id": "efe48ed3-d78d-44a4-e0bd-08df49923e17",
  "title": "Lost dog - Old Town",
  "type": "Lost",
  "species": "Dog",
  "status": "Active",
  "areaText": "Vilnius, Old Town",
  "photos": [ { "id": "a5150b4d-29c0-4230-e0be-08df49923e17", "position": 0 } ],
  "exactLocation": { "latitude": 54.6812, "longitude": 25.287, "radiusMetres": 500 },
  "approximateLocation": { "latitude": 54.681549, "longitude": 25.286543, "radiusMetres": 500 },
  "chipMatchFound": false,
  "version": "AAAAAAAA4pE=",
  …
}
```

```bash
LISTING=efe48ed3-d78d-44a4-e0bd-08df49923e17
VERSION="AAAAAAAA4pE="
```

What happened:

- `latitude`/`longitude` is where the pet was last seen. Only you and staff see it; everybody else gets
  `approximateLocation`, rounded to about 300 m.
- The description, breed, colour, size and collar help the AI analysis compare animals. Do **not** write a phone number,
  e-mail or address there: the text is sent to the AI model (contacts are removed automatically as a safety net).
- `chipMatchFound` is `true` when you send a `chipNumber` and a Found listing with the same microchip number already exists.
  Then read `GET /api/listings/{id}/chip-matches` (step 5).
- The photos are re-encoded as JPEG without metadata (no GPS position from the camera).

| If you get | It means |
|---|---|
| `400` with `errors` | A field is missing or wrong; each field lists its codes, for example `"latitude": ["latitude.required"]` |
| `401` | No or expired token: refresh it (step 6) |
| `409 …/problems/active-listing-limit` or `daily-listing-limit` | You reached the number of active listings, or of new listings today |
| `413` / `415` | A photo is too large, or not JPEG, PNG or WebP |

## Step 4 - Find the listing

Searching is open to everyone, no token needed:

```bash
curl -k "$GATEWAY/api/listings?type=Lost&species=Dog&q=terrier&pageSize=5"
```

`200 OK`:

```json
{
  "items": [
    {
      "id": "efe48ed3-d78d-44a4-e0bd-08df49923e17",
      "title": "Lost dog - Old Town",
      "type": "Lost",
      "species": "Dog",
      "areaText": "Vilnius, Old Town",
      "occurredOn": "2026-11-20",
      …
    }
  ],
  "page": 1,
  "pageSize": 5,
  "total": 1
}
```

Useful filters: `from`/`to` (dates), `lat`, `lon` and `radiusKm` (search around a point; `sort=distance` orders by distance),
`page` and `pageSize`. Read one listing with `GET /api/listings/{id}`; without a token you get the public view.

## Step 5 - Read the possible matches

Only the author can read the matches of a listing; anyone else gets `404`, exactly as for a listing that does not exist.

```bash
curl -k $GATEWAY/api/listings/$LISTING/matches -H "Authorization: Bearer $ACCESS"
```

`200 OK`:

```json
{
  "analysisState": "Analysed",
  "chipItems": [],
  "moreChipMatches": 0,
  "items": [
    {
      "listingId": "5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10",
      "title": "Found dog - Uzupis",
      "kind": "Vector",
      "scorePercent": 82,
      "distanceBand": "From1To5Km",
      "daysApart": 2,
      "reasons": ["SameSpecies", "SimilarAppearance", "Nearby", "CloseInTime"],
      …
    }
  ]
}
```

- `chipItems` are exact matches by microchip number (`kind: "Chip"`, 100 %); `items` are suggestions of the AI analysis
  (`kind: "Vector"`), best first, at most 10.
- `analysisState` tells where the analysis is: `Pending` and `Analysing` right after publishing, then `Analysed`. On a
  freshly started local system without the AI analysis it is `Unavailable` and `items` stays empty; the chip matches still work.
- Not the right animal? Hide a suggestion: `POST /api/listings/{id}/matches/{counterpartId}/dismissal` (undo with `DELETE`).

## Step 6 - Keep the session alive

The access token lives 15 minutes. Exchange the refresh token for a new pair:

```bash
curl -k -X POST $GATEWAY/api/auth/refresh \
  -H "Content-Type: application/json" \
  -d "{\"refreshToken\":\"$REFRESH\"}"
```

`200 OK` with a new `access_token` and a new `refresh_token`: store both and drop the old ones. Sending the old refresh token
again is treated as theft:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.2",
  "title": "Unauthorized",
  "status": 401,
  "detail": "Invalid refresh token.",
  "traceId": "00-0d3c659f2283bc04b8c97da60fc63854-8d51a404b4448ff7-03"
}
```

## Step 7 - Close the listing when the pet is home

```bash
curl -k -X POST $GATEWAY/api/listings/$LISTING/close \
  -H "Authorization: Bearer $ACCESS" \
  -H "Content-Type: application/json" \
  -d '{"reason":"Reunited"}'
```

`200 OK`:

```json
{ "id": "efe48ed3-…", "status": "Closed", "closeReason": "Reunited", "closedAt": "2026-11-23T18:51:10.5206463+00:00", … }
```

The listing leaves the search and the matches of other listings at once. `POST /api/listings/{id}/reopen` brings it back;
`DELETE /api/listings/{id}` deletes it. Your own listings, with their status, are in `GET /api/my/listings`.

## What a failure looks like

Every error has the same shape, so one handler covers them all. Publishing without the required fields:

```bash
curl -k -X POST $GATEWAY/api/listings -H "Authorization: Bearer $ACCESS" -F type=Lost
```

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "species": ["species.required"],
    "occurredOn": ["occurredOn.required"],
    "latitude": ["latitude.required"],
    "longitude": ["longitude.required"],
    "radiusMetres": ["radiusMetres.required"]
  },
  "traceId": "00-46df2bdb9d2dc5bb815af1d643af064c-eff1da2520565c7e-03"
}
```

Show the field errors next to the fields, retry `429` and `503` after `Retry-After`, and log the `traceId`.

## Where to go next

- Contact requests: `POST /api/contact-requests`, then `GET /api/my/contact-requests` (needs a verified e-mail).
- Edit a listing: `PUT /api/listings/{id}` with the `version` you received, so a concurrent change answers `409` instead of
  being overwritten.
- The full list of operations, fields, examples and errors: [reference/main.html](reference/main.html) and
  [reference/auth.html](reference/auth.html).
