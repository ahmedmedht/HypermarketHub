param([string]$Dotnet = "dotnet")
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$config = Get-Content "$root/.local/config.json" | ConvertFrom-Json
if (Test-Path "$root/.local/processes.json") {
  $previous = Get-Content "$root/.local/processes.json" | ConvertFrom-Json
  foreach ($entry in $previous) { if (Get-Process -Id $entry.Id -ErrorAction SilentlyContinue) { throw 'Existing service processes detected. Run Stop-Local.ps1 first.' } }
}
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Jwt__PublicKeyPath = "$root/.secrets/public.pem"
$env:Services__Key = $config.ServiceKey
$env:Services__InventoryUrl = 'http://127.0.0.1:5102'
$processes = @()
$port = 5101
foreach ($service in @('Identity','Inventory','Sales')) {
  $env:ConnectionStrings__Database = "Server=$($config.SqlServer);Database=$($config.Prefix)_$service;Integrated Security=True;Encrypt=True;TrustServerCertificate=True"
  $env:ASPNETCORE_URLS = "http://127.0.0.1:$port"
  if ($service -eq 'Identity') { $env:Jwt__PrivateKeyPath = "$root/.secrets/private.pem" }
  else { Remove-Item Env:Jwt__PrivateKeyPath -ErrorAction SilentlyContinue }
  $dll = "$root/src/$service.Api/bin/Debug/net10.0/$service.Api.dll"
  if (!(Test-Path $dll)) { throw 'Build the solution first: dotnet build' }
  $process = Start-Process -FilePath $Dotnet -ArgumentList @('"' + $dll + '"') -WorkingDirectory $root -WindowStyle Hidden -PassThru -RedirectStandardOutput "$root/.local/$service.log" -RedirectStandardError "$root/.local/$service.error.log"
  $processes += @{ Id = $process.Id; Service = $service; StartedTicks = $process.StartTime.ToUniversalTime().Ticks.ToString() }
  $port++
}
$processes | ConvertTo-Json | Set-Content "$root/.local/processes.json"
Write-Host 'Started Identity :5101, Inventory :5102, Sales :5103 on loopback only. Logs: .local/'
