---
name: testing-strategy
description: Testing strategy for AIAnimalFind (.NET 10) — UNIT TESTS ONLY with xUnit v3 + Moq (+ bUnit for Blazor components), no integration/E2E/Docker; AC traceability. Use when planning, writing or verifying tests.
---

# Testing strategy — unit tests only

> **Decision 2026-10-04 (human):** the project uses **only unit tests with Moq**. No integration tests,
> no Testcontainers/Docker, no `WebApplicationFactory`, no Playwright E2E, no tests against Azure.
> Anything that needs a real database, HTTP pipeline or cloud resource is verified **manually** (local run against
> the Azure SQL dev DB) and recorded in the QA report as "manual check", not as an automated test.

| Level | Tool | What | Where |
|---|---|---|---|
| Unit | xUnit v3, FluentAssertions/Shouldly, **Moq** | Domain rules, validators, endpoint handlers (called as methods), services, token/refresh logic, ranking math, startup/config validation, health-check logic | `tests/<Service>.UnitTests` |
| Component (unit) | bUnit + Moq | Blazor components & admin pages (services mocked) | `tests/Web.UnitTests` |
| Contract (unit) | Snapshot/approval tests on event JSON | Integration events don't break | `tests/Contracts.Tests` |

## How to make code unit-testable
- Endpoint logic lives in handler methods/classes that take their dependencies as interfaces → call them directly in
  tests with Moq mocks and assert on the returned `TypedResults` (`Results<Ok<T>, ProblemHttpResult>` etc.).
- Wrap infrastructure behind interfaces (`IUserStore`/`UserManager<T>` via mocks, `IRefreshSessionRepository`,
  `ISigningKeyProvider`, `IImageEmbeddingProvider`, `IClock`/`TimeProvider`) — never mock `DbContext` directly.
  `UserManager<T>` can be mocked with `new Mock<UserManager<T>>(Mock.Of<IUserStore<T>>(), null, ...)`.
- EF Core queries/migrations, real SQL, rate-limiter middleware wiring and Identity's real hashing pipeline are **not**
  covered by automated tests → list them as manual checks in the QA report.

## Moq rules
- Pin Moq ≥ 4.20.72 in `Directory.Packages.props` (versions without SponsorLink).
- Prefer `MockBehavior.Strict` for security-relevant collaborators (token issuing, password checks) so unexpected
  calls fail; `Loose` elsewhere. Verify important interactions with `Verify(..., Times.Once)`.
- No mocking of types you own when a simple fake/stub is clearer (e.g. `FakeTimeProvider`, `FakeEmbeddingProvider`).

## Rules
- Test names: `Method_Scenario_ExpectedResult` or Gherkin scenario name. Tag with AC: `[Trait("AC", "US-1/S2")]`.
- Every endpoint handler has an **authorization test matrix** at unit level (anonymous / User / other User (IDOR) /
  Moderator / Admin) via a constructed `ClaimsPrincipal`; policy registration is asserted by inspecting endpoint metadata
  where possible, otherwise it is a manual check.
- AI provider is faked (`FakeEmbeddingProvider` returning deterministic vectors); ranking tests use hand-crafted vectors.
- No `Thread.Sleep`; use `FakeTimeProvider`. Tests independent, parallel-safe, no network, no Docker, no file system state.
- Changed code coverage target ≥ 80% lines (`dotnet test --collect:"XPlat Code Coverage"`), but meaningful asserts > coverage.
- CI runs `dotnet test` on the unit test projects only — no Docker or Azure needed.

## Azure SQL usage limit (human decision 2026-10-05)
- Run the app or SQL tools against the Azure SQL dev DB **only when really necessary** — i.e. the behaviour cannot be
  verified with unit tests (migrations, DB constraints, real concurrency, a defect that was found live).
- Keep such runs minimal: only the checks that need the DB, all in one short session, then stop Auth.Api so the
  serverless DB can pause. Don't repeat checks whose code paths did not change.
- Everything else: verify with unit tests.
