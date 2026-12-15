# AIAnimalFind Web - the front end

`src/Web/AIAnimalFind.Web` is the user interface of AIAnimalFind: a **Blazor Web App on .NET 10**. People publish Lost and
Found listings with photos and a place on a map, search listings, see possible matches, contact each other, and staff
moderate the listings in `/admin`. The interface is in English.

| Document | What it is |
|---|---|
| [diagrams/web-architecture.svg](diagrams/web-architecture.svg) | The architecture of the front end: browser, the Web host, pages, components, services, the APIs behind it |
| [diagrams/user-flows.svg](diagrams/user-flows.svg) | The four main user flows, page by page |
| [screenshots/](screenshots/) | Desktop and phone screenshots, taken by the end-to-end tests |
| [../tests/AIAnimalFind.Web.UnitTests](../tests/AIAnimalFind.Web.UnitTests) | Component tests (bUnit) and unit tests of the services |
| [../tests/AIAnimalFind.Web.E2ETests](../tests/AIAnimalFind.Web.E2ETests/README.md) | Two end-to-end tests in a real browser (Playwright) |
| [../README.md](../README.md), section "Running Web locally" | How to run Web, every setting |

## 1. Architecture

![Front-end architecture](diagrams/web-architecture.svg)

Web is a **backend for frontend**. The browser receives finished HTML pages from Web and sends forms back to it. It never
calls an API itself: Web calls Auth and Main through the API gateway, on the server, with the access token it keeps in the
encrypted session cookie.

### Component structure

| Layer | Folder | What is in it |
|---|---|---|
| **Pages** (routable components, `@page`) | `Components/Pages` | 30 pages: home, search, listing details, new/edit/close/delete listing, possible match, report, contact the author, register, sign in, e-mail verification, account and account deletion, my listings, contact requests, `/admin` (moderation queue, staff view of a listing, users and roles), error, not found, privacy |
| **Reusable components** | `Components/Layout`, `Account`, `Listings`, `Contact` | 25 components used by several pages. Layout: `MainLayout`, `AdminLayout`, `SiteHeader`, `SiteFooter`, `ErrorSummary`, `FieldMessage`, `Icon`, `SkipLink`. Forms: `EmailInput`, `PasswordInput`, `SubmitButton`. Listings: `ListingCard`, `ListingFormFields` (shared by New and Edit), `PhotoPicker`, `LocationPicker`, `PlaceSuggestions`, `MatchCard`, `PossibleMatches`. Contact: `ContactBlock`, `ContactCard` |
| **Services for API calls** | `Auth`, `Main`, `Places` | Typed `HttpClient` clients behind interfaces: `IAuthApiClient` (register, sign in, refresh, me), `IAuthAccountClient` (verification, deletion), `IAuthUsersClient` (roles, Admin), `IMainApiClient` (listings, photos, matches, reports, contact requests, moderation), `IPlaceSearchProvider` (geocoding). Each returns a result type (`AuthResult`, `MainResult<T>`) instead of throwing, and a problem mapper turns the API's `ProblemDetails` into field errors and messages |
| **Form models and validators** | `Components/Account/*Input.cs`, `Main/*Input*.cs` | `RegisterInput`, `LoginInput`, `ListingFormInput`, `ContactInputs`, `ManageInputs`; validators `CredentialsValidator`, `ListingInputValidator` |
| **Hosting** | `Hosting`, `Program.cs` | Security headers and content security policy, the exception handler, status code pages, antiforgery, upload size limit, cookie authentication with token refresh, role policies |
| **Static assets** | `wwwroot` | One style sheet (`css/site.css`, design tokens + components), 5 small JavaScript modules, fonts, images |

Pages stay thin: they bind a form model, call a service and render the result. Everything shared (the header, the error
summary, the listing form, the photo and map pickers, the match cards) is a component, so New listing and Edit listing use
the same `ListingFormFields`, and every page that lists listings uses `ListingCard`.

### A request, step by step

1. The browser sends `POST /listings/new` (a multipart form with an antiforgery token and the session cookie).
2. ASP.NET Core checks the antiforgery token and the cookie; when the access token is about to expire, the cookie handler
   refreshes it with Auth first.
3. The `NewListing` page validates the form (`ListingInputValidator`). With errors, it renders the same page with the
   values kept, an error summary and a message next to each field.
4. Otherwise it calls `IMainApiClient.CreateListingAsync`, which sends the request through the gateway to Main with the
   Bearer token.
5. Main answers `201`: the page redirects to the new listing (or to the possible-match page when the microchip number
   already belongs to a Found listing). Main answers with a problem: the mapper turns it into field errors or a message,
   and the page renders it.

### Running in Azure

Since 25 November 2026 Web runs in Azure Container Apps behind HTTPS:
https://ca-aianimalfind-web-dev-sdc3.thankfulflower-5e63d238.swedencentral.azurecontainerapps.io (the address changes when
the project moves to another subscription). It scales to zero when idle, so the first page after a pause takes about 1-2
minutes; Web shows that instead of failing (see "Waking up after a pause" in section 4). What the hosted Web adds
(FEAT-018, FEAT-019, ADR-0028, ADR-0031):

- **Sign-in keys survive restarts**: the Data Protection key ring that protects the session and antiforgery cookies is kept
  in a private Blob container and wrapped with a Key Vault key, so users stay signed in when the app sleeps or a new version
  starts. A key ring that cannot be read stops the start-up instead of silently creating a new one.
- **`/alive`**: an anonymous liveness endpoint for the platform's probes; it touches no database.
- **Real client address**: forwarded headers are trusted only from private network ranges with a hop limit, so the
  platform proxy is accepted and a header sent by a visitor is not. Web calls the gateway on its environment-internal
  address and passes the visitor's address on, so the gateway's and Auth's per-address limits see each visitor, also on
  the first request after a pause (checked on the live site on 25 November 2026).
- **Start-up checks**: outside Development the app refuses to start with a wildcard `AllowedHosts`, a non-HTTPS service
  address or a missing Data Protection setting.
- It signs in to Blob and Key Vault with its own managed identity (no secret).

## 2. User flows

![User flows](diagrams/user-flows.svg)

| Flow | Pages |
|---|---|
| **Owner of a lost pet** | Home, "I lost a pet" -> sign in or register (the person comes back to the form) -> New listing (photos, place on the map or coordinates, date, description) -> Listing details (own view with the exact point) -> Possible matches (microchip matches first, then AI suggestions; "Not my pet" hides one) -> contact the finder -> Close listing ("Reunited") |
| **Finder** | Home, "I found a pet" -> New Found listing with the microchip number -> when Main finds a Lost listing with the same number at once, the Possible match page opens; otherwise the listing details -> contact the owner -> My listings |
| **Visitor** | Browse (text, type, species, dates, place and distance) -> a card (approximate area only) -> Listing details -> Contact the author (signed in, verified e-mail) -> the author accepts or declines in Contact requests -> both see the contact details |
| **Moderator / Admin** | Report a listing (any signed-in user) -> `/admin` moderation queue -> staff view of the listing (exact data, audit) -> remove or restore with a reason; Admin: users and roles. Other users get "Access denied" |

## 3. Technology choices and why

| Choice | Why | Alternatives considered |
|---|---|---|
| **Blazor Web App, .NET 10** | One language and one toolchain with the services (C#, the same `dotnet build`/`test`); Razor components give the component model; the diploma stack is .NET | React/Angular SPA (a second language, a second build, a token in the browser) |
| **Static server-side rendering** (no `@rendermode`, no WebSocket, no WebAssembly) | The pages are forms and lists, not a live editor: the server renders them in one request. Sign-in must set an HttpOnly cookie, which only a normal HTTP request can do (an Interactive Server circuit cannot). Nothing to download before the first page (fast on a phone), works without JavaScript, no circuit to keep per visitor (cheap hosting) | **WebAssembly**: a multi-MB download and the token in the browser. **Interactive Server**: a permanent WebSocket per visitor and no cookies from components. Both can still be added per page when a page needs live interaction (ADR-0011) |
| **Backend for frontend, session in an encrypted HttpOnly cookie** | The refresh token never reaches JavaScript (an XSS cannot steal it); the services need no CORS; one place refreshes tokens (serialised per session, so two tabs never use a refresh token twice) | Tokens in browser storage, a server-side session store (needs Redis or a database: cost) |
| **Plain CSS with design tokens**, no CSS framework | A small, fully controlled design system ("Lamp-post"): colour, type and spacing tokens, mobile-first, ~30 breakpoints; nothing unused is shipped | Bootstrap, Tailwind (a build step or a large style sheet) |
| **Progressive enhancement with 5 small ES modules** | Every page works without JavaScript; scripts only add comfort: show/hide password, the double-submit guard and spinner, the countdown after a 429, the map picker, photo previews. Same-origin modules only, so the content security policy forbids inline script | blazor.web.js interactivity (not needed for these pages) |
| **Leaflet + OpenStreetMap**, geocoding through Web | Free, no API key; the place search goes through Web, which limits and caches the calls (the Nominatim usage policy) and keeps the visitor's address out of the third party's logs (ADR-0019) | Google Maps / Azure Maps (keys, cost) |
| **bUnit + xUnit + Moq; Playwright for 2 browser tests** | Components are tested fast and in isolation (no server, no browser); two end-to-end tests prove the whole chain in a real browser | Selenium (slower, more set-up) |

## 4. Forms, validation, errors and loading states

### Forms with validation

- Every form is an `EditForm` posted to the same page with an **antiforgery token**; `novalidate` turns off the browser's
  own bubbles so all messages look the same and are read by screen readers.
- **Validation on the server, before any API call**: `CredentialsValidator` (e-mail, password rules, the two passwords
  equal), `ListingInputValidator` (type, species, date not in the future, coordinates, radius 50-10,000 m, area 3-100
  characters, photo count, type and size, chip number). The API validates again; its `400` problem is mapped back onto the
  same fields, so a rule known only to the API still appears next to the right field.
- A refused form comes back with the **values kept**, an **error summary** at the top ("Please correct the marked fields."),
  a **message under each wrong field** (`FieldMessage`), `aria-invalid="true"` and `aria-describedby` on the field, and the
  **focus on the first wrong field** (or on the summary for forms without fields). See
  [screenshots/phone-2-publish-form-errors.png](screenshots/phone-2-publish-form-errors.png).

### Global error handling

| Where | What happens |
|---|---|
| An unhandled exception anywhere | `UseExceptionHandler("/error")`: the **Error** page ("Something went wrong", a Reload link back to the same safe path). The trace id is logged, never shown with an exception text or stack trace |
| An unknown address or `404` | `UseStatusCodePagesWithReExecute("/not-found")`: the **Not found** page |
| An API answers with a problem | The service returns a failed result (never throws to the page); the problem mapper turns it into field errors or one message: not found / not yours, a conflict (stale version, limit reached), "temporarily unavailable" for `5xx` and timeouts |
| `429` Too many requests | The submit button is disabled with a countdown until `Retry-After` has passed |
| An expired session | The cookie handler refreshes the token; when Auth refuses, the person is signed out and sent to `/login?returnUrl=...` |
| An old or forged form (antiforgery failure) | `AntiforgeryFailureMiddleware` answers `400` with the site's own error page instead of the framework's bare answer |
| No role | The **Access denied** page |
| A broken configuration at start | `StartupFailureReporter` stops the start with the name of the wrong setting |

### Loading states

Pages are rendered on the server, so a page arrives with its data: there is no empty page waiting for data. Loading states
exist where a person waits:

- **Sending a form**: the button is disabled after the first click (`data-submit-once`, no double listing or double
  account). Upload forms (new and edited listing) change the button to "Publishing, please wait..." with a **spinner**, and a
  hidden live region announces it to screen readers.
- **After a 429**: the countdown on the button and an announcement when sending is possible again.
- **The AI analysis**: while the photo is being analysed, the possible-matches section of a new listing says "We are still
  analysing your photo." (a live status region) and later shows the suggestions; it also explains a failed or unusable
  analysis, and says when the suggestions are not available.
- **The map and the current location**: "Finding your location..." while the browser locates the person.

### Waking up after a pause (FEAT-019)

In Azure the services and databases sleep when idle and need up to about 100 seconds to wake. Web handles that without
hiding real failures (ADR-0031):

- **Pages that read** (home page recent listings, search, listing details) wait at most 5 seconds. Then Web starts one
  background wake-up of the services and shows **"The service is waking up, this can take up to a minute."** (search and details answer `503` with
  `Retry-After`; the home page stays a normal page). A small script (`wake.js`) asks Web's `GET /wake/status` and reloads
  the page when the services are ready; without JavaScript a **Try again** link does the same.
- **Sign-in, registration, Google sign-in and publishing** make one attempt that may wait up to 120 seconds. After 5 seconds
  the form shows the same "waking up" line in a status region, so the person knows why it waits. A request is repeated once only when the gateway
  says it did not forward it, so a listing or an account is never created twice.
- The timeouts are layered so that each layer gives up after the one inside it: database retries, then the gateway
  (110/115 s), then Web (120 s), then the platform (240 s).

## 5. Responsive layout

- **Mobile first**: the base style is the phone layout; wider screens add columns at `36em`, `44em`, `48em`, `56em`, `60em`
  and `75em` (about 30 media queries in `site.css`).
- On a phone the header links fold into a native **Menu** disclosure (`<details>`), forms are one column with full-width
  fields, the listing details put the photo above the facts, and the search filters stack above the results. On a desktop the
  header shows all links, the details page has two columns, and the search has the filters beside the results.
- Touch targets are at least 44 px; text sizes use `rem`; images scale to their box; `prefers-reduced-motion` turns off
  animation.
- The phone end-to-end test checks on a 390x844 screen that the home page, the account page and the publish form (also
  with errors) are **never wider than the screen**.

| Desktop (1280 px) | Phone (390 px) |
|---|---|
| ![Listing published, desktop](screenshots/desktop-2-listing-published.png) | ![Home with the menu open, phone](screenshots/phone-1-home-menu-open.png) |
| ![Search result, desktop](screenshots/desktop-3-search-result.png) | ![Publish form with errors, phone](screenshots/phone-2-publish-form-errors.png) |

## 6. Tests

### Component tests (bUnit)

`tests/AIAnimalFind.Web.UnitTests`: 4,087 test cases (about 2,000 test methods, many of them theories) for Web, run by `dotnet test` and in CI. Each component test
renders the component with bUnit, with the services replaced by Moq mocks, and checks the markup, the behaviour and the
accessibility attributes. Key components:

| Component | Test file | What is checked (examples) |
|---|---|---|
| `NewListing` + `ListingFormFields`, `ListingDetails`, `MyListings` | `Components/ListingPagesTests.cs` (39), `Design/ListingFormDesignTests.cs` (14) | An empty form shows field messages, focus and the summary; a valid form calls the API and redirects (chip match decides where); API refusals land on the field; public vs. author view; 404/410/429/503 states; an expired token ends the session |
| `SearchListings` + `ListingCard` | `Components/SearchListingsPageTests.cs` (20) | Filters round-trip through the query string, paging, empty state, distance only (never coordinates), 429 and 503 messages |
| `PossibleMatches` + `MatchCard` | `Components/PossibleMatchesSectionTests.cs` (21) | Pending/Analysing/Unavailable states, chip matches first, badge, "Not my pet" |
| `LocationPicker` | `Components/LocationPickerTests.cs` (20) | Coordinates without a map, place suggestions, errors on the fields |
| `Register` | `Components/RegisterPageTests.cs` (12) | Field messages with `aria-invalid` and focus, duplicate e-mail, throttling disables the button, Auth unavailable |
| `SiteHeader`, `PasswordInput`, `SubmitButton`, `ErrorSummary` | `Components/LayoutComponentsTests.cs` (18) | Anonymous and signed-in header, roles, the menu disclosure, no token in the markup |
| `Error`, `NotFound` | `Components/ErrorPagesTests.cs` (9) | No exception text, a safe Reload link |

### End-to-end tests (Playwright)

`tests/AIAnimalFind.Web.E2ETests`, run on demand against a running system (Web, gateway, Auth, Main):

1. **`NewOwner_PublishesALostListingWithAPhoto_AndFindsItInThePublicSearch`** (desktop): register, publish a Lost listing with
   a photo and coordinates, see the new listing page, find it in the search and open it from the card.
2. **`PublishForm_OnAPhone_ShowsTheFieldErrors_AndNoPageScrollsSideways`** (phone, 390x844, touch): the menu disclosure,
   registration, a refused publish form (summary, field messages, `aria-invalid`, focus on the first wrong field, the chosen
   value kept), and no page wider than the screen.

How to run them: [tests/AIAnimalFind.Web.E2ETests/README.md](../tests/AIAnimalFind.Web.E2ETests/README.md). Both passed on
the local system on 24 November 2026 (the screenshots in this folder come from that run) and against the live site in
Azure on 25 November 2026 (`E2E_BASE_URL` set to the address in section 1; open the site once first, because the first
request after a pause can take longer than the tests' 15-second page timeout).

## 7. Limits

- The AI suggestions need the AI analysis (Azure Functions + the Claude API). The Function App is deployed, but the
  Claude API key is not set yet, so on the live site and locally the possible matches say the analysis is not available
  (the microchip matches work).
- The end-to-end tests need the running system, so they are not part of the CI pipeline: there they are skipped.
- On the live site the first page after a pause is slow (apps and databases wake up, up to about 2 minutes): the page says
  so and reloads itself when ready; later pages are fast. The project keeps no always-on replica, to stay within the
  free budget.
