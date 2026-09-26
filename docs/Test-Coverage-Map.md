# Behavioral test coverage map

The delivered suite covers the implemented business workflows at three levels. Unit tests isolate decisions and application ports. Integration tests execute actual SQL Server migrations and HTTP hosts. End-to-end tests call three separately running APIs and their background coordinator. There is no frontend, so browser automation would not test an implemented feature.

| Area | Unit / component evidence | Real SQL / HTTP evidence | Running-process E2E evidence |
|---|---|---|---|
| Identity | Account lockout/reset; password and email boundaries; request validators | Register, login, me, refresh, logout; password rehash; expired tokens; replay and family isolation | Owner/Staff/Customer login; customer registration; refresh/logout and revoked refresh rejection |
| Staff administration | Role and credential validation | Owner creates/lists/enables/disables staff; self/owner protection; missing accounts | Staff creation; customer denied staff creation/status changes |
| Product catalog | InventoryService create/edit/get/search; normalization; validation; stale version | HTTP catalog CRUD; SQL unique barcode; search and query boundaries | Create/read/edit/search; deactivate/reactivate; duplicate barcode rejected |
| Stock | Product invariants; InventoryService adjustment/ledger; capacity limits | Actual transaction rollback, rowversion and competing reservations | Receive stock; forbidden Customer adjustment/ledger; final stock conservation |
| Reservations | Stable request hash; replay/mismatch; unavailable item; tombstone; release/finalize fences | Internal HTTP reserve/release/finalize; constraints, replay, concurrent stock and compensation | Exercised through Sales worker during checkout, cancellation, fulfillment and rejection |
| Orders | Seven-state transition matrices; canonical checkout hash; ownership; malformed priced responses; decimal totals | Create/read/list/cancel/fulfill HTTP; unique idempotency key; rowversion; customer filters | Checkout/replay; foreign customer denied; cancel/fulfill; inactive, missing and insufficient products; price ceiling restoration |
| Recovery | Coordinator transient failures, callbacks and retry jitter; terminal no-op | Lost confirmation/finalization acknowledgments; actual worker receives a synthetic HTTP 503 then retries successfully | Polls durable state transitions across independently running services |
| Security / transport | Validator boundaries and credential policy | JWT signature/issuer/audience/expiry; roles; field errors; headers; proxy spoofing; rate limiting | Role and ownership denials; input rejection; unauthorized internal endpoint |
| Schema / architecture | Assembly dependency rules | Three schema contract tests compare generated ERD data with SQL columns, types, nullability, PK/FK/delete actions and unique indexes | Readiness checks verify each service reaches its own database |

Read `InventoryUseCaseTests`, `OrderStateTests`, `CredentialAndBoundaryTests` and `UseCaseTests` in the main test project. The SQL project contains `ApiWorkflowTests`, `PersistenceWorkflowTests`, `WorkerIntegrationTests`, `SchemaContractTests` and the existing concurrency/security regression classes.

## Why several layers matter

A mock store cannot prove SQL rollback. A SQL transaction test cannot prove a deployed HTTP client sends the right service key. A successful checkout cannot prove another customer's order is protected. The layers intentionally overlap on critical rules while testing different failure boundaries.

## Extend a workflow

For a returns feature, first define who may return which order and how much stock may be restored. Add domain transition and quantity tests, application failure tests, SQL uniqueness/concurrency tests, then a running-process return scenario. Add a new migration rather than rewriting an already applied migration. Regenerate the ERD and rerun schema contract tests. Do not use live production data as a fixture.

## Scope and limits

These tests cover the current backend, not every possible .NET test or future retail feature. DTO getters and framework internals do not need duplicated implementation-shaped tests. Line coverage is measured separately in [Coverage-Summary.md](Coverage-Summary.md); uncovered lines and surviving mutants remain visible. The load probe is bounded, and the mutation experiment covers Account.cs only. Remote CI, prolonged load, cloud failover and independent penetration testing have not been executed.

## Change safely

Write a failing behavioral test, make the smallest fix, rerun the affected suite, then run the full relevant checks. A schema change needs a new numbered migration, tests against fresh and upgraded staging databases, plus a rollback/forward-fix plan. Review API changes with consumers and providers. Keep secrets and Newman reports out of Git.

References: [ASP.NET Core integration testing](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests?view=aspnetcore-10.0), [FsCheck](https://fscheck.github.io/FsCheck/), [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/), [BenchmarkDotNet](https://benchmarkdotnet.org/articles/overview.html).
