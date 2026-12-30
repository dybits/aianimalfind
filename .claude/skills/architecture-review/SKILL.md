---
name: architecture-review
description: Checklist and principles for reviewing a story and designing solutions in the AIAnimalFind .NET 10 microservices on Azure (service boundaries, contracts, events, data, threat model, ADRs).
---

# Architecture review

## Principles
1. **Database per service.** Never query another service's DB. Need data? → event-carried state or HTTP query.
2. **Commands sync, facts async.** Synchronous HTTP for user-facing queries; state changes travel as JSON documents in Blob Storage + Event Grid (ADR-0016/0017/0018; no Service Bus).
   Publishers use **outbox**; consumers are **idempotent** and tolerate out-of-order delivery.
3. **Contracts are versioned** in `src/BuildingBlocks/Contracts` (`ListingChangedV1`). Additive changes only; breaking → new version.
4. **Authorization lives in each service** (policies), not only in the UI or gateway.
5. **Simplest thing that works.** No new service/resource without a clear reason; estimate monthly cost for new Azure resources.
6. **Privacy by design** — data minimisation, fuzzed public location, PII never in events unless required.
7. **Secrets only in Azure Key Vault** (locally and in Azure) — and prefer Managed Identity so there is no secret at all.
8. **AI behind interfaces** (`ITraitExtractor`, `IAuthorContextExtractor`, `ITextEmbeddingProvider`) so models/providers can change.

## Review checklist for a story
- [ ] Every AC is implementable and testable; edge cases missing? add them (log change).
- [ ] Which service owns each new piece of data?
- [ ] New endpoints: route, verb, auth policy, validation, pagination, error codes (ProblemDetails).
- [ ] New events: producer, consumers, payload, idempotency key, retry/DLQ behaviour.
- [ ] Migrations: backward compatible (expand → migrate → contract), indexes (incl. spatial index for `geography`; vector index (DiskANN) only when measured need — exact `VECTOR_DISTANCE` by default, ADR-0003).
- [ ] Performance targets (p95), caching, background processing for slow AI work.
- [ ] Failure modes: AI provider down, Event Grid delivery delay / dead-letter, Blob unavailable → user-visible behaviour.
- [ ] Threat model STRIDE-light: spoofing, tampering, repudiation (audit), info disclosure, DoS (rate limits, upload size), elevation.
- [ ] Privacy page impact: does the feature change what is collected, stored, shown, e-mailed, sent to a third party, set as a cookie or kept? Name the `/privacy` section to change (or "none") in `02-architecture.md` section 7 (FEAT-015).
- [ ] Secrets: can Managed Identity avoid it? Otherwise list each secret (Key Vault name `Section--Key`, owner service, who reads it) in `02-architecture.md`; vault missing → Azure resources table.
- [ ] Observability: logs (no PII), metrics, traces, alerts.
- [ ] Does this need an ADR? (new technology, new service, data ownership change, irreversible choice) → yes = write it.
