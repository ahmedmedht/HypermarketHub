# Testing HypermarketHub

Testing categories overlap: one SQL-backed HTTP test can be an integration, functional and security test at the same time. There is no finite list of "all .NET tests" and no reason to duplicate the same checks in xUnit, NUnit and MSTest. This project uses xUnit consistently, with additional tools for different questions.

## What is implemented

| Category | Question answered | Implementation |
|---|---|---|
| Unit | Does one business rule work? | Account lockout/reset, product stock and order transitions |
| Component/use case | Does application orchestration work with controlled dependencies? | OrderService and OrderCoordinator with small handwritten test doubles |
| Validation | Are missing, duplicate and out-of-range inputs rejected? | FluentValidation tests, including null nested items and field errors |
| Property based | Does an invariant hold over many generated inputs? | FsCheck: stock conservation, exact decimal totals, bounded jitter; 300 cases per property |
| Architecture | Do references preserve service/layer boundaries? | Assembly dependency assertions; no EF/web/Infrastructure references in Application |
| SQL integration | Does it work on the real database engine? | Fresh SQL Server databases with actual migration scripts, transactions and rowversion |
| Database/schema | Do database constraints provide defense in depth? | SQL check constraints, unique barcode index and finalization migration default |
| API functional | Is the HTTP status, body and authorization correct? | WebApplicationFactory hosts with real SQL Server |
| Contract | Do consumer requests and provider response shapes agree? | InventoryClient HTTP-handler tests plus real Inventory-host recovery test |
| Security regression | Are identified trust boundaries enforced? | JWT issuer/audience/expiry/signature, roles, ownership, registration, lockout, replay, proxy spoofing, rate limiting, headers |
| Concurrency | What happens when requests race? | Six reservations for one unit; duplicate idempotency keys; stale rowversion |
| Recovery/fault injection | Can a workflow resume after a dependency committed? | Lost Sales confirmation after successful Inventory reservation; transient HTTP failure retains pending work |
| End to end | Do three independent running processes work together? | Postman/Newman: login, stock receipt, checkout, cancellation and fulfillment |
| Smoke | Are hosts and their databases reachable? | Run-Tests -Suite Smoke checks six health endpoints |
| Mutation | Would tests notice deliberately broken source? | Stryker mutates Account.cs and reports killed/surviving/no-coverage mutants |
| Microbenchmark | How much time/allocation does a tiny operation need? | BenchmarkDotNet ReserveAndRestore and CalculateRetry |
| Bounded load probe | How does the running read API respond to a small burst? | .NET LoadProbe, at most 150 requests and five workers, loopback only |
| Regression | Does a previously found defect stay fixed? | Every reproducible defect gets a permanent test; not a separate framework |
| Dependency assessment | Are known package advisories present? | NuGet vulnerability scan including transitive dependencies |

Coverage is a measurement, not another test category. The coverage collector records visited lines/branches; it cannot prove assertions are meaningful. Contract tests here are in-repository compatibility checks, not a deployed Pact broker or a complete OpenAPI breaking-change gate.

Not executed: prolonged soak/stress/spike tests, external penetration testing, cloud failover/backup-restore drills or browser/UI tests (there is no frontend). Those require a representative isolated environment and operational objectives. Do not run stress tools against a company production system as a learning exercise.

## One-time setup

Run from the repository root in PowerShell 7 with SDK 10.0.401. On the delivery machine:

```powershell
$env:DOTNET_ROOT = 'C:/Users/mehisen/Documents/Codex/.tools/dotnet'
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
dotnet --version
dotnet restore --locked-mode
```

On another machine install the SDK selected by global.json; the private path above is not portable. Prepending PATH also lets Stryker and BenchmarkDotNet find the correct SDK when they launch child processes.

## Run each suite

```powershell
# Fast: domain + application + validation + property + architecture
./scripts/Run-Tests.ps1 -Suite Fast

# Consumer contracts do not need SQL
./scripts/Run-Tests.ps1 -Suite Contract

# Development/test SQL Server only; never point this at production
$env:TEST_SQL_CONNECTION = 'Server=localhost;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
./scripts/Run-Tests.ps1 -Suite Sql
./scripts/Run-Tests.ps1 -Suite Security
./scripts/Run-Tests.ps1 -Suite All
./scripts/Run-Tests.ps1 -Suite Coverage

# More expensive optional checks
./scripts/Run-Tests.ps1 -Suite Mutation
./scripts/Run-Tests.ps1 -Suite Benchmark

# Requires all three running APIs
./scripts/Run-Tests.ps1 -Suite Smoke
npm exec --yes --package=newman@6.2.1 -- newman run postman/HypermarketHub.postman_collection.json -e .local/HypermarketHub.local.postman_environment.json --delay-request 2500
```

SQL tests create three databases named `HH_Test_<random-guid>_<service>`, apply the committed scripts and delete those exact generated names during teardown. They do not use your HypermarketHub databases or silently fall back to EF InMemory. The SQL login needs database creation/deletion permission on a **test** instance. An interrupted process can leave test databases; inspect their exact names before any manual cleanup.

Run a single behavior while debugging:

```powershell
dotnet test tests/HypermarketHub.SqlTests --filter 'FullyQualifiedName~Concurrent_checkouts_cannot_oversell'
dotnet test tests/HypermarketHub.DomainTests --filter 'Category=Property'
```

TRX results are in TestResults. Coverage XML is nested under `TestResults/Coverage/<project>/<run-id>/coverage.cobertura.xml`. Compare reports by assembly/file; do not add percentages from overlapping assemblies. There is no dishonest blanket 100% coverage claim or production readiness gate based solely on coverage.

## Read a test

`Fifth_failure_locks_for_exactly_fifteen_minutes` arranges an account and a fixed timestamp, acts by recording five failures, then asserts the boundary just before and at expiration. No Thread.Sleep or real fifteen-minute wait is required. The inactive-account login test uses a counting password-hasher test double to prove verification occurs before rejection; it does not pretend a noisy wall-clock timing assertion proves constant-time authentication.

`Concurrent_checkouts_cannot_oversell` uses separate DbContexts and concurrent operations. It asserts exactly one success and zero remaining stock. Serializable isolation can still produce SQL deadlock 1205; the losing workflow must retry. Sorted product access reduces lock inversions but does not prove deadlocks impossible.

`Crash_after_reservation_is_recovered_without_second_deduction` deliberately commits Inventory while leaving Sales pending. It then reconstructs the coordinator and verifies one deduction and a confirmed order. This reproduces a particular crash window; it is not comprehensive chaos engineering.

## Mutation results and how to use them

Stryker changes one expression at a time and reruns relevant tests. A killed mutant makes a test fail, a survivor does not, no-coverage means its code was not reached, and ignored means the tool excluded it. Open the HTML report under `tests/HypermarketHub.DomainTests/StrykerOutput/<timestamp>/reports`.

The initial scoped run on Account.cs produced 34 mutants: 20 killed, 8 survived, 2 no-coverage and 4 ignored by Stryker's block filter; score 66.67%. Survivors were string/default-value mutations, including replaced error messages and initial values overwritten by the factory; unvisited strings belong to the simple refresh/audit records in the same file. Do not add brittle exact-message assertions just to inflate a score. Review whether a survivor affects a real requirement. The baseline break threshold is explicitly 60%, not a claim of exhaustive testing. This score covers Account.cs only, not the entire repository.

## Local load probe

First run the services and Seed-Demo. The following reads private credentials locally without printing them:

```powershell
$config = Get-Content .local/config.json | ConvertFrom-Json
$login = Invoke-RestMethod http://127.0.0.1:5101/api/v1/auth/login -Method Post -ContentType application/json -Body (@{email=$config.CustomerEmail;password=$config.CustomerPassword} | ConvertTo-Json)
$env:LOAD_ACCESS_TOKEN = $login.accessToken
try {
  dotnet run -c Release --project tools/LoadProbe -- http://127.0.0.1:5102/api/v1/products/ 50 2
} finally { Remove-Item Env:LOAD_ACCESS_TOKEN }
```

The probe warms up once, then reports status counts, elapsed time, throughput, p50 and p95. It returns a nonzero exit code for any non-200 result. A 429 usually means the shared IP window was already consumed by previous requests; wait for a new window. Never disable production rate limits to make a benchmark look better. BenchmarkDotNet measures isolated CPU operations, while this probe also includes HTTP, JWT, serialization and SQL. Neither measures realistic retail capacity or long-term memory behavior.

## Change safely

Write a failing behavioral test, make the smallest fix, rerun the affected suite, then run the full relevant checks. A schema change needs a new numbered migration, test against a fresh database and a staging database at the previous version, plus a rollback/forward-fix plan. Review API changes with both consumers and providers. Keep secrets and Newman reports out of Git.

References: [ASP.NET Core integration testing](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests?view=aspnetcore-10.0), [FsCheck](https://fscheck.github.io/FsCheck/), [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/), [BenchmarkDotNet](https://benchmarkdotnet.org/articles/overview.html).
