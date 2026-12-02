# AIAnimalFind.Web.E2ETests - browser tests

Two end-to-end tests of the Web app in a real Chromium (Microsoft Playwright for .NET, xUnit v3). They are the only tests that
need a running system; all other tests are unit tests. Without `E2E_BASE_URL` both are **skipped**, so `dotnet test` on the
solution and the CI pipeline need neither a browser nor a server.

| Test | Screen | What it proves |
|---|---|---|
| `LostListingJourneyTests.NewOwner_PublishesALostListingWithAPhoto_AndFindsItInThePublicSearch` | desktop 1280x800 | Register (signs in) -> publish a Lost listing with a photo and coordinates -> the listing page shows it -> the public search finds it by a word of the description -> the card opens the same listing |
| `PhoneFormValidationTests.PublishForm_OnAPhone_ShowsTheFieldErrors_AndNoPageScrollsSideways` | phone 390x844, touch | The header menu opens on a phone; register; a refused publish form shows the error summary, the message under the field, `aria-invalid`, the focus on the first wrong field and keeps the chosen value; no page is wider than the screen |

Every run creates a fresh account (`e2e-<id>@example.test`) and listing, so the tests depend on no existing data.

## Run

1. Start the system: Auth, Main, the gateway and Web (the repository `README.md`, "Running Web locally").
   Locally any database works, for example LocalDB.
2. Once, install the browser (about 120 MB, into `%LOCALAPPDATA%\ms-playwright`):

   ```powershell
   dotnet build tests/AIAnimalFind.Web.E2ETests
   pwsh tests/AIAnimalFind.Web.E2ETests/bin/Debug/net10.0/playwright.ps1 install chromium
   ```

3. Run the tests against Web:

   ```powershell
   $env:E2E_BASE_URL = 'https://localhost:7201'
   dotnet test tests/AIAnimalFind.Web.E2ETests
   ```

| Variable | Meaning |
|---|---|
| `E2E_BASE_URL` | The address of the running Web app. Not set: the tests are skipped |
| `E2E_OWNER_EMAIL`, `E2E_OWNER_PASSWORD` | A **pre-verified** test account for the publishing journey (publishing needs a verified e-mail address, FEAT-028; a fresh account cannot click the link of its e-mail). Read at run time, never stored in the repository or the logs. Not set: the journey is skipped |
| `E2E_HEADED=1` | Show the browser window and slow the steps down |
| `E2E_SCREENSHOTS` | Folder for the screenshots of the important steps (default: `screenshots` in the output folder) |

The local development certificate is accepted (`IgnoreHTTPSErrors`); never point the tests at a production site: they
create accounts and listings.
