# Docker explained and practical setup

## First fix the host prerequisite

On this machine Docker Desktop opens, but its engine reports `HCS_E_HYPERV_NOT_INSTALLED`, `hasNoVirtualization=true` and "No virtualization available". As a result docker info/version return HTTP 500. This is a Windows/WSL2 prerequisite failure before any project container starts.

Check Task Manager > Performance > CPU > Virtualization. If disabled, enable the appropriate virtualization option in the computer's firmware using the manufacturer's instructions. In Windows, enable Virtual Machine Platform and Windows Subsystem for Linux. Microsoft documents `wsl --install --no-distribution` as a setup route; run it from an administrator PowerShell if those features are missing, then restart Windows when requested. Save your work before restarting. On a virtual machine, the host administrator may need to expose nested virtualization.

After restarting, open Docker Desktop in Linux containers mode and run `docker info`. Continue only when it reports a working server. Do not use factory reset, delete Docker's VHDX, unregister distributions or remove volumes to fix this prerequisite. Those actions risk data loss and do not enable firmware virtualization.

References: [Microsoft WSL troubleshooting](https://learn.microsoft.com/en-us/windows/wsl/troubleshooting), [Docker Desktop virtualization troubleshooting](https://docs.docker.com/desktop/troubleshoot-and-support/troubleshoot/topics/).

## Understand what Compose starts

The SQL container has an independent named volume. It does not reuse your Windows SQL Server databases. The initialize container waits for SQL readiness, applies migrations, creates per-service runtime logins and bootstraps the Owner. The three APIs then start. An initialization job exiting with code 0 is normal; it has completed its one-time work.

An image is the packaged application; a container is a running instance; a network lets containers address each other; a volume persists data. Dockerfile builds each API with an SDK stage and runs it with the ASP.NET runtime as a non-root user. Compose adds read-only root filesystems, a writable temporary directory and reduced capabilities for APIs.

Inside Compose, Sales calls `http://inventory:8080`. Inside a container, localhost refers to that same container. On your Windows host, Postman calls ports 5101, 5102 and 5103. SQL is reachable from host development tools at `localhost,14333` and from containers as `sql:1433`.

## Run the project

Run from the repository root in PowerShell 7:

```powershell
./scripts/Stop-Local.ps1
# Only the first time; it refuses to overwrite an existing .env
./scripts/New-DockerEnvironment.ps1
docker compose config --quiet
docker compose up --build -d
docker compose ps -a
docker compose logs --tail=80 initialize
./scripts/Run-Tests.ps1 -Suite Smoke
./scripts/Seed-Demo.ps1 -Profile Docker
```

Allow SQL initialization time before smoke checks. If a check fails, inspect `docker compose logs --tail=100 sql initialize identity inventory sales` and correct the actual error before retrying. Never publish logs containing secrets. The generated .env and .secrets are excluded from Git and image build context; key files are mounted read-only at runtime.

Import `postman/HypermarketHub.postman_collection.json` and `.local/HypermarketHub.docker.postman_environment.json`. Select the Docker environment and run all folders in order with 2500 ms delay. Docker Owner and demo passwords are separate from the native local configuration. Seed-Demo remembers its synthetic Docker credentials in ignored `.local/docker-demo.json` and does not print them.

## Daily commands

```powershell
docker compose ps -a
docker compose logs --tail=100 sales
docker compose logs -f sales
# Ctrl+C exits log following, not the service
docker compose restart sales
docker compose up --build -d
docker compose down
```

Use up --build after a code change to rebuild and recreate affected services. down stops/removes this stack's containers/network while preserving its volume. Adding -v removes persistent SQL data and is not part of routine shutdown. Do not regenerate .env while reusing a volume whose logins have the previous passwords. Deleting containers does not reset stored passwords.

## Run .NET SQL tests against the container

The SDK runs tests from the host and SQL runs in Docker. The test fixture creates separate random test databases on that development engine. Load the generated SA password locally without printing it:

```powershell
$entry = Get-Content .env | Where-Object { $_ -like 'SQL_SA_PASSWORD=*' }
$password = $entry.Substring('SQL_SA_PASSWORD='.Length)
$env:TEST_SQL_CONNECTION = "Server=localhost,14333;User ID=sa;Password=$password;Encrypt=True;TrustServerCertificate=True"
try {
  ./scripts/Run-Tests.ps1 -Suite All
} finally {
  Remove-Item Env:TEST_SQL_CONNECTION
  Remove-Variable password,entry
}
```

Administrative access is required here only to create/drop disposable test databases. Runtime API containers use separate logins limited to their own database. Never use the production database host as TEST_SQL_CONNECTION.

## Development versus production

Compose uses Development mode, loopback HTTP and development SQL trust. Production needs the controls in SECURITY.md and Database-Operations.md. Container execution remains unverified because of the host prerequisite failure; see Verification.md for native results. After fixing virtualization, run this walkthrough and record the actual result.
