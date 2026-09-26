param(
  [ValidateSet('Fast','Sql','All','Coverage','Contract','Security','Mutation','Benchmark','Smoke')][string]$Suite = 'All',
  [string]$Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$previousConnection = $env:TEST_SQL_CONNECTION
Push-Location $root
try {
  if ($Suite -in @('Sql','All','Coverage','Security')) {
    if (!(Test-Path .env)) { throw 'Run Start-Docker.ps1 first.' }
    $entry = @(Get-Content .env | Where-Object { $_ -like 'SQL_SA_PASSWORD=*' })
    if ($entry.Count -ne 1) { throw '.env must contain exactly one SQL_SA_PASSWORD entry.' }
    $password = $entry[0].Substring('SQL_SA_PASSWORD='.Length)
    $env:TEST_SQL_CONNECTION = "Server=127.0.0.1,14333;User ID=sa;Password=$password;Encrypt=True;TrustServerCertificate=True"
  }
  & "$PSScriptRoot/Run-Tests.ps1" -Suite $Suite -Dotnet $Dotnet
} finally {
  $env:TEST_SQL_CONNECTION = $previousConnection
  Remove-Variable password,entry -ErrorAction SilentlyContinue
  Pop-Location
}
