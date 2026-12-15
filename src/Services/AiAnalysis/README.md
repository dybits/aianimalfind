# AiAnalysis (FEAT-007)

Azure Functions (.NET 10 isolated, Flex Consumption) that turns the photos of a listing into merged traits (Claude Haiku 5.5, structured output)
and one embedding (Azure OpenAI `text-embedding-3-small`, native `vector(1536)` in the `ai` database). It has **no HTTP API**: Main and this
service exchange JSON documents in Blob Storage (ADR-0016).

```
Main (local)  ->  listing-state/{listingId:N}.json   (Main writes, this service reads)
              ->  Event Grid BlobCreated  ->  ListingStateTrigger (blob trigger, Event Grid source)
this service  ->  ai-results/matches/{listingId:N}.json   (this service writes, Main reads)
DailyMaintenance (timer 00:15 UTC)  ->  opens the database only when ai-control/next-due.json or a dead letter says there is work
```

## The author text (FEAT-016, ADR-0026)

The listing state document may carry `authorText`: the description, breed, colour, size and collar the author wrote, **after Main removed e-mails,
phone numbers, links and @handles** (`AuthorTextScrubber`, which this service runs again). It is present only for an Active listing with a photo.
Title, chip number, exact location, area, contacts and the account id are still never sent.

- The photo steps never see the text (the prompt `traits-v1` and the chain keys are unchanged, so cached steps stay valid).
- After the photos, one **context step** (prompt `context-v1`, schema `author-context-v1`) asks the model, text only, for at most 400 characters of
  plain English facts about the animal. The text goes into the request as a JSON-escaped, delimited block that is labelled as untrusted data.
- The result is cached in `ai.ListingContexts` under a key that does not depend on the photos (prompt version, model, species, cleaned text): a text
  edit costs one call, none when the cleaned text did not change, and a photo edit never repeats it. The context step is not counted in
  `Ai:MaxCallsPerCycle`, but it is counted in the daily and per-author caps.
- The one embedding is built from the AI traits plus `Reporter notes: {facts}`. Without text it is exactly the old string, so no listing is re-embedded.
- The cleaned copy lives in five columns of `ai.Listings` only while the listing is Active; closing or removing clears it at once. The facts row stays
  until the 30-day purge. A deferred step is retried by the daily run (`ContextDueAt`).
- Logs: events 9150 (done), 9151 (reused), 9152 (deferred), 9153 (failed); counters `ai.context.*`. Counts and codes only, never the text or the facts.

Projects: `AiAnalysis.Domain` (entities, no EF) <- `AiAnalysis.Application` (handlers, chain, guards) <- `AiAnalysis.Infrastructure`
(EF Core `AiDbContext` schema `ai`, Claude, Azure OpenAI, Blob, Key Vault) <- `AiAnalysis.Functions` (host, the two functions).
Tests: `tests/AiAnalysis.UnitTests` (xUnit v3, Shouldly, Moq; nothing touches Azure).

## Configuration

Names are the app settings that Bicep owns (INFRA-004); do not rename them. Locally copy `local.settings.sample.json` to `local.settings.json`
(git-ignored). The sample holds **no secret**.

| Setting (env form) | Meaning |
|---|---|
| `KeyVault__Uri` | the only thing needed to reach the vault (`https://kv-aianimalfind-dev-sdc3.vault.azure.net/`) |
| `ConnectionStrings__AiDb` | Azure SQL connection string **without credentials** (`Authentication=Active Directory Managed Identity` in Azure, `Active Directory Default` locally); start-up fails when it carries `Password` or `User ID` |
| `StateStorage__blobServiceUri` | the documents storage account; also the identity-based connection of the blob trigger (`StateStorage__credential=managedidentity` in Azure) |
| `AzureWebJobsStorage__accountName` | the function's own storage account (host, `ai-control`) |
| `DeadLetterStorage__blobServiceUri`, `DeadLetterStorage__containerName` (default `eventgrid-deadletter`) | the dedicated dead-letter account of the Event Grid subscription (INFRA-005); the daily run lists, replays and removes the dead letters there |
| `AzureOpenAI__Endpoint`, `AzureOpenAI__EmbeddingDeployment` | the embedding deployment; Entra only, no key |
| `Ai__Enabled` (optional, default `true`) | the kill switch; `false` = no model call, photos stay pending (takes effect on restart) |
| `Ai__DailyClaudeCallCap` (200), `Ai__PerUserCallsPer24Hours` (25), `Ai__MaxCyclesPerListingPerDay` (10) | usage caps (US-7) |
| `Ai__Claude__Model` (`claude-haiku-5-5`), `Ai__Claude__Pricing__*` | model id and the prices used for the cost estimate |

**The one secret** is the Anthropic API key: Key Vault secret `Anthropic--ApiKey` -> configuration key `Anthropic:ApiKey`. It is read by name at
start-up (the function's identity may read that one secret only, so the vault is never listed), is allow-listed, must not be set anywhere else
(start-up fails if it is), and is never logged. While the secret holds the placeholder `UNSET` (or is empty) the service is "AI disabled: key
missing": no model call is made, photos stay `Pending`, one warning (event 9001) is logged per instance.

### How the human sets the key (agents never see it)

```bash
# Prompt without echo, write to the vault, forget the variable. Then restart the function so it reads the new value.
# The key goes through a private temporary file (--file), never through the command line, where other processes could read it.
KEY_FILE=$(umask 077; mktemp) && read -rs ANTHROPIC_KEY && printf '%s' "$ANTHROPIC_KEY" > "$KEY_FILE" && unset ANTHROPIC_KEY
az keyvault secret set --vault-name kv-aianimalfind-dev-sdc3 --name Anthropic--ApiKey --file "$KEY_FILE" --encoding utf-8 --output none; rm -f "$KEY_FILE"
az functionapp restart --name func-aianimalfind-dev-sdc3 --resource-group rg-aianimalfind-dev-sdc3
```

Set a spend limit in the Anthropic console as well (outside Azure). The code caps calls (200 per day, 25 per author per 24 h) but cannot see the console.

## Run locally

```bash
az login                                   # the developer identity: Key Vault, Blob, Azure OpenAI, Azure SQL (Active Directory Default)
cp src/Services/AiAnalysis/AiAnalysis.Functions/local.settings.sample.json src/Services/AiAnalysis/AiAnalysis.Functions/local.settings.json
cd src/Services/AiAnalysis/AiAnalysis.Functions && func start
```

`func start` needs Azure Functions Core Tools v4 and an `AzureWebJobsStorage__accountName` your identity can use (Storage Blob Data Owner and
Queue Data Contributor on `stfnaianimalfinddevsdc3` for the host). Stop it when you are done: a running host keeps its listeners open.

Trigger it by hand with a sample Event Grid event (replace the id with a real `listing-state` document name; the function reads the
**current** blob, never the event body):

```bash
curl -X POST "http://localhost:7071/runtime/webhooks/blobs?functionName=Host.Functions.ListingStateTrigger" \
  -H "Content-Type: application/json" -H "aeg-event-type: Notification" \
  -d '[{"topic":"/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-aianimalfind-dev-sdc3/providers/Microsoft.Storage/storageAccounts/staianimalfinddevsdc3",
        "subject":"/blobServices/default/containers/listing-state/blobs/11111111222233334444555555555555.json",
        "eventType":"Microsoft.Storage.BlobCreated","id":"00000000-0000-0000-0000-000000000001","eventTime":"2026-10-19T10:00:00Z",
        "data":{"api":"PutBlob","contentType":"application/json","blobType":"BlockBlob","url":"https://staianimalfinddevsdc3.blob.core.windows.net/listing-state/11111111222233334444555555555555.json"},
        "dataVersion":"","metadataVersion":"1"}]'
```

End-to-end checks (Main local -> blob -> Event Grid -> Azure) run against the deployed function.

## Database

Migrations never run at start-up and the design-time factory never loads Key Vault. Apply with an explicit connection string typed in the shell
(never written to a file):

```bash
dotnet ef database update --project src/Services/AiAnalysis/AiAnalysis.Infrastructure --startup-project src/Services/AiAnalysis/AiAnalysis.Functions \
  --context AiDbContext --connection "Server=tcp:sql-aianimalfind-dev-sdc3.database.windows.net,1433;Database=ai;Authentication=Active Directory Default;Encrypt=Strict;Connect Timeout=60"
```

Once, as the SQL Entra admin, grant the function's managed identity least privilege on the `ai` database only:

```sql
CREATE USER [func-aianimalfind-dev-sdc3] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [func-aianimalfind-dev-sdc3];
ALTER ROLE db_datawriter ADD MEMBER [func-aianimalfind-dev-sdc3];
```

The `ai` database is on the serverless free offer: it pauses when idle and the first connection after that takes up to a minute (the EF retry
strategy and `Connect Timeout=60` cover it). Only documents and the single daily run touch it; there is no poller.

## Publish (the human or the orchestrator, after approval)

```bash
cd src/Services/AiAnalysis/AiAnalysis.Functions
func azure functionapp publish func-aianimalfind-dev-sdc3
```

The Event Grid subscription (INFRA-004 phase 2) can only be created after the code is deployed. Publishing is not part of the build or CI.

## Observability

Logs go to Application Insights (`appi-aianimalfind-dev-sdc3`, Entra ingestion). Events 9001-9199 carry ids, codes and counts only - never photo
bytes, traits, descriptions, the author text or the facts extracted from it, prompts, model output, the key or the author reference. Per step: tokens and estimated cost (9111); per cycle: the
day total (9140). The meter `AIAnimalFind.AiAnalysis` is registered in-process (counters `ai.photos.*`, `ai.claude.*`, `ai.cost.microusd`,
`ai.embedding.calls`, `ai.merge.conflicts`, `ai.context.*`; histograms `ai.chain.duration`, `ai.claude.duration`).

Saved KQL query for the failure-rate condition (more than 50 % failed of attempted in one hour); no paid alert rule (Gate 2, Q4):

```kusto
let window = 1h;
let failed = toscalar(traces | where timestamp > ago(window) and tostring(customDimensions.EventId) == "9112" | count);
let done = toscalar(traces | where timestamp > ago(window) and tostring(customDimensions.EventId) == "9111" | count);
print Failed = failed, Succeeded = done, FailureRate = todouble(failed) / max_of(1.0, todouble(failed + done))
```

Daily cost: `traces | where tostring(customDimensions.EventId) == "9140" | summarize arg_max(timestamp, *) by Day = tostring(customDimensions["prop__Day"])`.

## Operating rules worth knowing

- A photo is analysed at most once per position of the chain: a step is cached by `SHA-256(included preceding photos | prompt version | model)`. Removing a photo
  reuses every earlier step; a new prompt version or model starts again only when a listing changes.
- Deferred and failed photos wait for the daily run at 00:15 UTC (one retry the day after a provider failure; none after a rejected request).
- Closed or Removed listings keep their data 30 days, then the daily run purges it; a deleted listing (tombstone) is purged at once.
- `Ai__Enabled=false` stops all model calls without a code change (Bicep owns the Azure app settings, so a lasting change goes through an INFRA change request; locally put it in `local.settings.json`).
