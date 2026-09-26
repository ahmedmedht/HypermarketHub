$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (Test-Path "$root/.env") { throw '.env already exists. Existing database passwords must not be overwritten.' }
New-Item -ItemType Directory -Force "$root/.secrets" | Out-Null
if (!(Test-Path "$root/.secrets/private.pem")) {
    $rsa = [Security.Cryptography.RSA]::Create(3072)
    [IO.File]::WriteAllText("$root/.secrets/private.pem", $rsa.ExportPkcs8PrivateKeyPem())
    [IO.File]::WriteAllText("$root/.secrets/public.pem", $rsa.ExportSubjectPublicKeyInfoPem())
    $rsa.Dispose()
}
$lines = @()
foreach ($name in @('SQL_SA_PASSWORD','IDENTITY_DB_PASSWORD','INVENTORY_DB_PASSWORD','SALES_DB_PASSWORD','OWNER_PASSWORD','SERVICE_KEY')) {
    $value = 'Hh!9aA' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    $lines += "$name=$value"
}
$lines | Set-Content "$root/.env"
Write-Host 'Created ignored .env. Use OWNER_PASSWORD for owner login. Run docker compose up --build -d.'
