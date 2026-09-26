param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
  & docker info --format '{{.ServerVersion}}'
  if ($LASTEXITCODE -ne 0) { throw 'Start Docker Desktop in Linux containers mode, then retry.' }
  if (!(Test-Path .env)) { & "$PSScriptRoot/New-DockerEnvironment.ps1" }
  & docker compose config --quiet
  if ($LASTEXITCODE -ne 0) { throw 'Docker Compose configuration is invalid.' }
  & "$PSScriptRoot/Stop-Local.ps1"
  $arguments = @('compose','up','-d')
  if (!$SkipBuild) { $arguments += '--build' }
  & docker @arguments
  if ($LASTEXITCODE -ne 0) { throw 'Docker startup failed. Inspect docker compose ps -a and the failing service logs.' }
  foreach ($port in @(5101,5102,5103)) {
    $deadline = [DateTime]::UtcNow.AddSeconds(120)
    do {
      try { $null = Invoke-WebRequest "http://127.0.0.1:$port/health/ready" -TimeoutSec 3; break }
      catch {
        if ([DateTime]::UtcNow -ge $deadline) { throw "Service on port $port did not become ready. Inspect docker compose logs --tail=80." }
        Start-Sleep -Milliseconds 500
      }
    } while ($true)
  }
  & "$PSScriptRoot/Run-Tests.ps1" -Suite Smoke
  & "$PSScriptRoot/Seed-Demo.ps1" -Profile Docker
  Write-Host 'Docker is ready. Import the collection and .local/HypermarketHub.docker.postman_environment.json, or run ./scripts/Run-E2E.ps1 -Profile Docker.'
} finally { Pop-Location }
