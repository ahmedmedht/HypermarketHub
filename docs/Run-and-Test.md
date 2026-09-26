# HypermarketHub: run and test everything

This walkthrough uses Docker for SQL Server and all three APIs. It is a backend: use Postman, HTTP requests and SQL inspection rather than expecting a storefront web page. All commands run from the repository root in PowerShell 7. Keep Docker Desktop running in Linux containers mode.

## 1. Start the complete application

On the delivery machine:

```powershell
cd C:\Users\mehisen\Documents\Codex\HypermarketHub
./scripts/Start-Docker.ps1
```

The helper checks Docker, generates development secrets only if missing, stops this project's native processes to release ports, builds the images, starts Compose, waits for readiness and prepares demo accounts. First startup downloads large images; later starts reuse cached layers. On a different machine, extract the source and change into that directory. Docker runs the APIs without requiring a host .NET SDK.

Five containers belong to this stack: sql, initialize, identity, inventory and sales. The initialize job applies migrations, creates restricted runtime database logins and bootstraps the Owner. Its successful exit code 0 is expected. The other four containers remain running. SQL data is kept in the project's named volume.

```powershell
docker compose ps -a
./scripts/Run-Tests.ps1 -Suite Smoke
```

Expected: SQL healthy, three APIs running, initialize exited 0, and all six health checks pass. Identity uses port 5101, Inventory 5102 and Sales 5103. Open http://127.0.0.1:5101/health/ready to check readiness. Each API exposes /openapi/v1.json in this development setup; there is no Swagger UI or frontend.

Do not run Initialize-Local for Docker. Do not regenerate .env when reusing an existing SQL volume: the stored SQL credentials must continue matching the configuration. The native Windows SQL databases and Docker databases are separate.

## 2. Run the full automated API demonstration

Install Node.js with npm on a new machine. Newman executes the supplied Postman collection. On this delivery machine Node/npm are already available.

```powershell
./scripts/Run-E2E.ps1 -Profile Docker
```

The runner checks readiness, prepares the three demo accounts and executes the collection in order with a 2500 ms delay. Allow several minutes. A successful current run completes 69 requests and 81 assertions with zero failures. Polling repeats an HTTP request when an asynchronous order is not yet ready, so a slow machine may make additional requests. Any failed assertion or HTTP execution failure makes the command fail.

Read the sanitized result in .local/e2e-summary.json. The raw .local/newman-e2e.json report can contain passwords and tokens: keep it private. Every demonstration intentionally creates synthetic accounts, products and orders. It does not delete previous demonstration data.

The journey covers login, registration, refresh/logout, staff administration, catalog changes, receiving stock, successful checkout, idempotent replay, cancellation, fulfillment, rejected orders, price-ceiling compensation, validation and access denials. Successful internal reservation effects run through Sales; SQL/HTTP integration tests also exercise the internal routes directly.

For manual Postman use, import postman/HypermarketHub.postman_collection.json and .local/HypermarketHub.docker.postman_environment.json. Select HypermarketHub Docker Private. Use Collection Runner, all folders in order, one iteration, 2500 ms delay. The scripts capture IDs, rowversions and tokens automatically. Choose the Docker environment, not the native Local environment.

## 3. Try each business feature manually

Start by sending the three role login requests. Credentials are already populated in your private Postman environment. Customer can browse and manage their own purchases. Staff manages products, stock and fulfillment. Owner can additionally create Staff and enable/disable accounts. Public registration always creates Customer.

| Feature | What to do | Expected behavior |
|---|---|---|
| Profile | Login, then GET auth/me | Current profile, no password hash |
| Staff | Owner creates Staff and lists users | 201, then a list containing the account |
| Product | Staff creates a product | 201; initial stock is zero |
| Receipt | Staff adds stock with the current version | 200; stock and ledger update together |
| Edit | Staff changes price/name with current version | 200 and a new rowversion |
| Checkout | Customer sends items, maximumTotal and UUID key | 202; poll Location until Confirmed |
| Replay | Repeat the same body and key | Same order; stock is not deducted twice |
| Cancel | Cancel a Pending/Confirmed order | Poll until Cancelled; reserved units return |
| Fulfill | Staff fulfills a different Confirmed order | Poll until Fulfilled; cancellation is blocked |
| Deactivate | Staff edits active to false | Product remains in management views but cannot be bought |
| Logout | Send the latest refresh secret, then reuse it | Logout 204; refresh rejected |

Paths and exact body fields are listed in docs/API.md and in every Postman request. Use a new idempotency UUID for a new purchase. If you change the body, do not reuse a key from an earlier purchase. Always GET the latest product version before a manual edit or stock adjustment.

An HTTP 202 only means durable work was accepted. Sales starts in Pending and its worker asks Inventory to reserve stock. Confirmation, rejection or compensation happens asynchronously. Fulfilled means staff committed the handover; this release does not process payments, taxes, returns or refunds.

## 4. Check failures and permissions

The collection already asserts the following. Reproduce them manually only with synthetic local data. A rejection is often the expected successful outcome of a negative test.

| Experiment | Expected result |
|---|---|
| No bearer token on a public business API | 401 |
| Customer creates a product or changes stock | 403 |
| Customer reads another customer's order | 404 to avoid revealing its existence |
| Negative price, null cart or invalid rowversion format | 400 with validation details |
| Reuse a stale but correctly formatted product version | 409; reload before deciding what to change |
| Duplicate barcode | 409 |
| Same checkout key with a different body | 409 |
| Request more stock than exists | Order becomes Rejected, stock is unchanged |
| Spending ceiling below reserved total | Compensation releases units; order becomes Rejected |
| Checkout an inactive or unknown product | Rejected |
| Cancel after fulfillment | 409 |
| Internal route without X-Service-Key | 401 |

JWTs expire after ten minutes plus small clock tolerance. If manual experimentation takes longer, login again. Refresh secrets rotate after each successful refresh; save the newest one. Reusing an older one triggers replay protection. Disabled accounts cannot log in or refresh, but existing access JWTs are not immediately revoked.

HTTP 429 means the rate limit was reached, not a broken API. Wait for a new one-minute window. Do not run several collections simultaneously. HTTP 500 is unexpected: retain the trace ID and inspect the relevant service logs. Never paste tokens or complete private environment files into an issue.

## 5. Run the .NET test suites

The tests run on the host; SQL integration tests connect to the Docker SQL instance and create isolated random HH_Test_* databases. They do not replace or clear the application databases. Install the SDK selected by global.json on another machine. On this machine select the supplied .NET 10 SDK first:

```powershell
$env:DOTNET_ROOT='C:/Users/mehisen/Documents/Codex/.tools/dotnet'
$env:PATH="$env:DOTNET_ROOT;$env:PATH"
dotnet --version
./scripts/Test-Docker.ps1 -Suite All
```

Test-Docker reads the development SQL password internally, fixes the target to loopback port 14333 and restores any previous TEST_SQL_CONNECTION afterward. Do not point these database-creation tests at a company production server.

```powershell
./scripts/Test-Docker.ps1 -Suite Fast
./scripts/Test-Docker.ps1 -Suite Sql
./scripts/Test-Docker.ps1 -Suite Contract
./scripts/Test-Docker.ps1 -Suite Security
./scripts/Test-Docker.ps1 -Suite Coverage
```

Fast runs domain, use-case, validation, property and architecture tests. Sql runs real persistence, HTTP, concurrency, schema and recovery tests. Contract and Security select relevant subsets. All runs 223 tests in the current version. Coverage runs the same three projects while collecting Cobertura XML. Results are under TestResults; the suites overlap, so do not add their counts together.

With Python available, run python tools/summarize_coverage.py after a full Coverage run to update docs/Coverage-Summary.md. Source-line coverage is not proof of every branch, meaningful assertions or absence of vulnerabilities. Read docs/Test-Coverage-Map.md to see which behaviors each layer tests.

## 6. Advanced testing and recovery experiments

```powershell
./scripts/Test-Docker.ps1 -Suite Mutation
./scripts/Test-Docker.ps1 -Suite Benchmark
```

Mutation uses Stryker on Account.cs only. Its documented baseline score is 66.67%; review survivors instead of asserting meaningless string details just to increase a number. Benchmark runs two short BenchmarkDotNet domain microbenchmarks. These optional commands take longer and are not substitutes for API or SQL tests. docs/Testing.md also includes a bounded read-only API load probe; it is not a capacity certification.

To observe dependency recovery in this local demo, stop Inventory, submit a new Customer checkout in Postman, then poll the order through Sales. It should remain durable and retryable. Restart Inventory and keep polling; an available product should eventually confirm. Backoff can reach 60 seconds, so allow more than a minute after restart.

```powershell
docker compose stop inventory
# Submit and inspect a new checkout using Postman.
docker compose start inventory
docker compose logs --tail=60 sales
```

Do not run the full collection while intentionally stopping a dependency: its readiness checks are supposed to fail. The automated SQL suite has more precise failure experiments, including a lost acknowledgement, concurrent attempts to buy one unit, and an actual worker retry after an injected HTTP 503.

After this experiment run the Smoke suite again. Test a new cart with stock available; a genuinely unavailable product correctly ends Rejected after recovery. A worker retry log is not itself a failed order.

## 7. Inspect the database and diagnose problems

In SQL Server Management Studio, connect to localhost,14333 with SQL Server authentication, login sa and the SQL_SA_PASSWORD value from your local .env. Use encryption and trust the local development certificate. This certificate exception is for the local container only. Do not expose the SQL port or reuse sa as an application login in production.

Expand HypermarketHub_Identity, HypermarketHub_Inventory and HypermarketHub_Sales. View the ERD PDF beside the tables. Start with read-only queries in the matching database:

```sql
SELECT TOP (20) Id, Email, Role, Active FROM dbo.Accounts;
-- Run the next query in HypermarketHub_Inventory.
SELECT TOP (20) Id, Name, Price, Stock, Active FROM dbo.Products;
-- Run the next query in HypermarketHub_Sales.
SELECT TOP (20) Id, Status, Total, Attempts, CreatedAt
FROM dbo.Orders ORDER BY CreatedAt DESC;
```

Do not edit stock or order status in SQL to repair a workflow: this bypasses domain rules, audit entries and cross-service compensation. Use the API and diagnose the original failure. Runtime containers already use separate database logins with access to their own database only. The initialize job and test fixture need broader rights for deployment/test setup.

```powershell
docker compose ps -a
docker compose logs --tail=80 initialize
docker compose logs --tail=80 identity inventory sales
docker compose logs -f sales
```

Ctrl+C stops following logs, not the service. If a port is occupied, stop the other application using it or inspect this project's native processes; do not kill unrelated software. If initialize exits nonzero, fix its logged migration/connection error before expecting APIs to start. Keep logs containing secrets private.

## 8. Stop, restart, change code and preserve data

```powershell
# Stop and remove this project's containers; retain SQL data.
docker compose down
# Start existing built images and prepare demo accounts again.
./scripts/Start-Docker.ps1 -SkipBuild
# Rebuild after editing application code.
./scripts/Start-Docker.ps1
```

Never add -v to a routine shutdown: it removes the database volume. Keep .env and .secrets across restarts. The source ZIP intentionally excludes these files. A fresh extraction with newly generated secrets is a new environment; it does not automatically recover data or match an old SQL volume.

After changing a rule, run Fast tests. After changing persistence or an API, run All and E2E. Add a new numbered migration for a schema change, regenerate diagrams with python tools/build_erd.py, and run Sql to compare generated schema metadata with SQL Server. Do not edit a previously applied migration: its stored checksum is checked.

Docker images copy code at build time. Saving a C# file does not update an existing container until you rebuild/recreate it. SQL migrations run in the initialize job. An initialized stack may need docker compose up --build -d --force-recreate initialize followed by Start-Docker when testing a newly added migration; first rehearse against disposable/staging data and review backward compatibility.

The Compose configuration is for local learning and testing. Production additionally needs trusted TLS, managed secrets, backups with restore drills, patched images, monitoring and a reviewed deployment/migration plan. See docs/Database-Operations.md for company and cloud workflows and docs/GitHub-and-CV.md before publishing the repository.
