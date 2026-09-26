param(
  [ValidateSet('Fast','Sql','All','Coverage','Contract','Security','Mutation','Benchmark','Smoke')][string]$Suite = 'Fast',
  [string]$Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
  function Invoke-Dotnet([string[]]$Arguments) {
    & $Dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet command failed with exit code $LASTEXITCODE" }
  }
  if ($Suite -eq 'Smoke') {
    foreach ($port in @(5101,5102,5103)) {
      foreach ($check in @('live','ready')) {
        $result = Invoke-WebRequest "http://127.0.0.1:$port/health/$check" -TimeoutSec 10
        if ($result.StatusCode -ne 200) { throw "Health check failed on $port" }
      }
    }
    Write-Host 'All six live/readiness checks passed.'
    return
  }
  if ($Suite -eq 'Mutation') {
    Invoke-Dotnet @('tool','restore')
    Push-Location tests/HypermarketHub.DomainTests
    try { Invoke-Dotnet @('stryker','--config-file','stryker-config.json') } finally { Pop-Location }
    return
  }
  if ($Suite -eq 'Benchmark') {
    Invoke-Dotnet @('run','-c','Release','--project','tools/Benchmarks','--','--filter','*','--job','short')
    return
  }
  if ($Suite -in @('Sql','All','Coverage','Security') -and !$env:TEST_SQL_CONNECTION) {
    throw 'Set TEST_SQL_CONNECTION to a development/test SQL Server master connection. These tests create and remove only randomly named HH_Test_* databases. Never use production.'
  }
  $projects = switch ($Suite) {
    'Fast' { @('tests/HypermarketHub.DomainTests','tests/HypermarketHub.Tests') }
    { $_ -in @('Sql','Contract','Security') } { @('tests/HypermarketHub.SqlTests') }
    default { @('tests/HypermarketHub.DomainTests','tests/HypermarketHub.Tests','tests/HypermarketHub.SqlTests') }
  }
  foreach ($project in $projects) {
    $arguments = @('test',$project,'-c','Release','--logger','trx','--results-directory',"TestResults/$Suite/$(Split-Path $project -Leaf)")
    if ($Suite -in @('Contract','Security')) { $arguments += @('--filter',"Category=$Suite") }
    if ($Suite -eq 'Coverage') { $arguments += @('--collect','XPlat Code Coverage','--settings','tests/coverage.runsettings') }
    Invoke-Dotnet $arguments
  }
} finally { Pop-Location }
