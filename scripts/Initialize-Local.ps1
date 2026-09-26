param([string]$SqlServer = "localhost", [string]$Dotnet = "dotnet")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$local = Join-Path $root '.local'
$secret = Join-Path $root '.secrets'
New-Item -ItemType Directory -Force $local, $secret | Out-Null
if (Test-Path "$local/config.json") { throw 'Local configuration already exists. Use Start-Local.ps1. Do not overwrite signing keys.' }
$rsa = [System.Security.Cryptography.RSA]::Create(3072)
[IO.File]::WriteAllText("$secret/private.pem", $rsa.ExportPkcs8PrivateKeyPem())
[IO.File]::WriteAllText("$secret/public.pem", $rsa.ExportSubjectPublicKeyInfoPem())
$rsa.Dispose()
function New-Secret { 'Hh!9aA' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)) }
$serviceKey = New-Secret
$ownerPassword = New-Secret
$staffPassword = New-Secret
$customerPassword = New-Secret
$config = @{
  SqlServer = $SqlServer; Prefix = 'HypermarketHub'; ServiceKey = $serviceKey
  OwnerEmail = 'owner@hypermarkethub.local'; OwnerPassword = $ownerPassword
  StaffEmail = 'staff@hypermarkethub.local'; StaffPassword = $staffPassword
  CustomerEmail = 'customer@hypermarkethub.local'; CustomerPassword = $customerPassword
}
$config | ConvertTo-Json | Set-Content "$local/config.json"
$env:DATABASE_SERVER = "Server=$SqlServer;Integrated Security=True;Encrypt=True;TrustServerCertificate=True"
$env:DATABASE_PREFIX = $config.Prefix
& $Dotnet run --project tools/Database -- apply $root --sample
if ($LASTEXITCODE) { throw 'Database provisioning failed.' }
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Jwt__PublicKeyPath = "$secret/public.pem"
$env:Jwt__PrivateKeyPath = "$secret/private.pem"
$env:ConnectionStrings__Database = "$env:DATABASE_SERVER;Database=HypermarketHub_Identity"
$env:Bootstrap__Email = $config.OwnerEmail
$env:Bootstrap__Password = $ownerPassword
try {
  & $Dotnet run --project src/Identity.Api -- --bootstrap-owner
  if ($LASTEXITCODE) { throw 'Owner bootstrap failed.' }
} finally { Remove-Item Env:Bootstrap__Password -ErrorAction SilentlyContinue }
Write-Host 'Local databases and owner initialized. Credentials are in ignored .local/config.json.'
Write-Host 'Next: ./scripts/Start-Local.ps1, then ./scripts/Seed-Demo.ps1'
