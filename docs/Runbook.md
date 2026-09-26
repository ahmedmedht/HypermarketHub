# Setup and operations

## Local Windows setup

Use PowerShell 7 and .NET SDK 10.0.401. Confirm `dotnet --version` from the repository root. The global.json pin prevents accidentally building the project with .NET 9. SQL Server must be running and your Windows identity must be able to create the three project databases.

For this delivered machine the private SDK command is:

```powershell
$dotnet = 'C:/Users/mehisen/Documents/Codex/.tools/dotnet/dotnet.exe'
& $dotnet --version
& $dotnet restore --locked-mode
& $dotnet build
# Already initialized in the delivered workspace; do not repeat Initialize here.
./scripts/Start-Local.ps1 -Dotnet $dotnet
./scripts/Seed-Demo.ps1
```

On another machine after installing the pinned SDK:

```powershell
dotnet restore --locked-mode
dotnet build
./scripts/Initialize-Local.ps1 -SqlServer 'localhost'
./scripts/Start-Local.ps1
./scripts/Seed-Demo.ps1
```

For a named SQL instance pass `-SqlServer '.\SQLEXPRESS'` or your actual instance. Initialization writes `.local/config.json` with generated credentials and `.secrets` with the RSA keys. It intentionally refuses to overwrite existing settings. If initialization fails halfway, inspect its output and use the Database tool to resume migrations; do not delete keys or databases blindly.

View credentials locally with `Get-Content .local/config.json` when you need them. Never paste its output into public issues or commit it. To inspect the databases in SSMS, connect to your local server with Windows authentication and expand the three HypermarketHub databases.

## SQL deployment

```powershell
$env:DATABASE_SERVER = 'Server=localhost;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
$env:DATABASE_PREFIX = 'HypermarketHub'
dotnet run --project tools/Database -- apply .
# Add --sample only for a demonstration environment.
```

The tool creates missing databases, maintains SchemaVersions, verifies SHA-256 migration checksums and applies each unapplied file in a transaction. Checksums normalize Windows/Linux line endings so a Git checkout does not look like a schema change. Run one migration job at a time. Identity.001, Inventory.001, Inventory.002 and Sales.001 are forward-only migrations. Never edit an applied script: add the next numbered script. The second Inventory migration introduces finalization of sold reservations.

`dotnet run --project tools/Database -- export .` writes a current EF schema snapshot under ignored `artifacts/schema`; it does not overwrite migrations. Review differences manually when designing new migrations. Back up real databases before migrations, validate the upgrade on staging and plan forward fixes rather than deleting data.

Optional APP_IDENTITY_PASSWORD, APP_INVENTORY_PASSWORD and APP_SALES_PASSWORD variables instruct the tool to create separate runtime SQL logins with read/write roles in their respective databases. They are used by Docker initialization. Existing passwords are not changed on reruns. Migration credentials must be separate from runtime credentials in production.

## Docker development option

For the step-by-step concepts, host virtualization diagnosis, automatic Docker demo accounts and container SQL test commands, read [Docker-Guide.md](Docker-Guide.md). For all test categories use [Testing.md](Testing.md); for company/cloud SQL access use [Database-Operations.md](Database-Operations.md).

Docker Desktop must be running in Linux containers mode. Stop the native services first to free ports 5101-5103.

```powershell
./scripts/Stop-Local.ps1
./scripts/New-DockerEnvironment.ps1
docker compose config --quiet
docker compose up --build -d
docker compose ps
docker compose logs --tail=100 identity inventory sales
```

The SQL container uses its own volume and is independent of Windows SQL Server. Initialization applies migrations and sample data and bootstraps an Owner. APIs run under separate SQL logins. Once the APIs are ready, run `./scripts/Seed-Demo.ps1 -Profile Docker` and import `.local/HypermarketHub.docker.postman_environment.json`. Docker credentials differ from native Windows credentials. Run the collection with the matching environment and a 2500 ms request delay.

This Compose file is explicitly Development mode with loopback-published HTTP and development SQL trust. It is not a production TLS deployment. `docker compose down` stops it while preserving the named volume. Do not add `-v` unless intentionally deleting all container data. Do not overwrite `.env` while reusing an initialized SQL volume because its saved passwords must match.

## Health and logs

`/health/live` indicates that the web host responds. `/health/ready` checks database connectivity. It does not guarantee that all dependencies are healthy or all migrations are current. Sales can accept work while Inventory is unavailable; monitor pending work separately.

Local process logs are in `.local/Identity.log`, `.local/Inventory.log` and `.local/Sales.log`. JSON events include service identity, request status/timing, trace IDs and relevant order IDs. Unexpected exceptions expose only a generic error to clients. Server logs intentionally avoid exception message details that could leak data; reproduce errors in a controlled debugging environment if more detail is necessary.

Useful SQL query against Sales:

```sql
SELECT Id, Status, CreatedAt, NextAttemptAt, Attempts
FROM Orders
WHERE Status IN ('Pending','CancellationPending','FulfillmentPending')
ORDER BY CreatedAt;
```

Investigate old pending records: verify Inventory readiness, service-key consistency, HTTP/TLS configuration, SQL reachability, and recent worker warnings. Restarting Sales resumes durable pending work. Do not manually set a pending order to Confirmed or Cancelled: that can disagree with stock.

## Common failures

| Symptom | Action |
|---|---|
| SDK 9 or SDK not found | Use the provided private SDK or install the pinned .NET 10 SDK |
| SQL login/certificate failure | Verify the instance and Windows identity; local trust is permitted only for this development setup |
| Port in use or DLL locked during build | Run Stop-Local, verify the old process exits, rebuild and restart |
| 401 | Log in again; inspect issuer, audience, key and expiry configuration |
| 403 | Use the role allowed by the endpoint |
| 404 for a known order | Check ownership; cross-customer access intentionally returns 404 |
| 409 product changed | GET the current product/version and reconsider the edit before retrying |
| 409 idempotency mismatch | Reuse the original body, or generate a new UUID for a genuinely new purchase |
| 429 | Slow down; run Postman with 2500 ms delay; lockout and rate limits are separate |
| Long Pending state | Inspect dependency health and worker logs; transient retries are durable |
| Login fails after repeated incorrect attempts | Wait for the 15-minute lock period; do not bypass it by editing SQL |

## Operating boundaries

Use one Sales replica initially. Parallel workers remain idempotent, but no lease/partition mechanism optimizes their work. Add shared limiting, job leases and queue transport when measured scale warrants them. Use real load tests to choose SQL indexes and transaction boundaries; no throughput or availability SLA is claimed here.

Before production: configure trusted TLS, restrict `/internal/*`, apply current SQL Server updates, review licensing, configure secret rotation, implement backup and restore validation, add alerting and a supported identity lifecycle, and review fraud/reservation-expiry requirements. Test restore and failure recovery, not just whether a backup file exists.
