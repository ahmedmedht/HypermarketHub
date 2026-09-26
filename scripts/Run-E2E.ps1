param([ValidateSet('Local','Docker')][string]$Profile = 'Local')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
  foreach ($port in @(5101,5102,5103)) {
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    do {
      try { $null = Invoke-WebRequest "http://127.0.0.1:$port/health/ready" -TimeoutSec 2; break }
      catch {
        if ([DateTime]::UtcNow -ge $deadline) { throw "Service on port $port is not ready. Inspect its local log or Docker logs." }
        Start-Sleep -Milliseconds 250
      }
    } while ($true)
  }
  & "$PSScriptRoot/Run-Tests.ps1" -Suite Smoke
  & "$PSScriptRoot/Seed-Demo.ps1" -Profile $Profile
  $environment = ".local/HypermarketHub.$($Profile.ToLowerInvariant()).postman_environment.json"
  $report = '.local/newman-e2e.json'
  & npm exec --yes --package=newman@6.2.1 -- newman run postman/HypermarketHub.postman_collection.json -e $environment --delay-request 2500 --reporters json --reporter-json-export $report
  $newmanExit = $LASTEXITCODE
  if (Test-Path $report) {
    $results = Get-Content $report -Raw | ConvertFrom-Json
    $summary = @{ profile=$Profile; requests=$results.run.stats.requests; assertions=$results.run.stats.assertions; failedScenarios=$results.run.failures.Count }
    $summary | ConvertTo-Json -Depth 6 | Set-Content .local/e2e-summary.json
    $summary | ConvertTo-Json -Depth 6 | Write-Output
  }
  if ($newmanExit -ne 0) { throw 'End-to-end scenarios failed. Inspect the private .local/newman-e2e.json report locally; do not commit or share tokens.' }
} finally { Pop-Location }
