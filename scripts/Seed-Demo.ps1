param([ValidateSet('Local','Docker')][string]$Profile = 'Local')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if ($Profile -eq 'Docker') {
  New-Item -ItemType Directory -Force "$root/.local" | Out-Null
  $dockerValues = @{}
  foreach ($line in (Get-Content "$root/.env")) {
    if ($line -match '^([A-Z_]+)=(.+)$') { $dockerValues[$Matches[1]] = $Matches[2] }
  }
  $demoPath = "$root/.local/docker-demo.json"
  if (!(Test-Path $demoPath)) {
    $demo = @{}
    foreach ($role in @('Staff','Customer')) {
      $demo["${role}Email"] = "$($role.ToLowerInvariant())@hypermarkethub.local"
      $demo["${role}Password"] = 'Hh!9aA' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    }
    $demo | ConvertTo-Json | Set-Content $demoPath
  }
  $config = Get-Content $demoPath | ConvertFrom-Json
  $config | Add-Member -NotePropertyName OwnerEmail -NotePropertyValue 'owner@hypermarkethub.local'
  $config | Add-Member -NotePropertyName OwnerPassword -NotePropertyValue $dockerValues['OWNER_PASSWORD']
} else { $config = Get-Content "$root/.local/config.json" | ConvertFrom-Json }
function Send-Json($url, $body, $headers = @{}) { Invoke-RestMethod $url -Method Post -ContentType 'application/json' -Body ($body | ConvertTo-Json -Depth 8) -Headers $headers }
$owner = Send-Json 'http://127.0.0.1:5101/api/v1/auth/login' @{email=$config.OwnerEmail;password=$config.OwnerPassword}
$headers = @{Authorization="Bearer $($owner.accessToken)"}
foreach ($role in @('Staff','Customer')) {
  $endpoint = if ($role -eq 'Staff') {'users/staff'} else {'auth/register'}
  try { $null = Send-Json "http://127.0.0.1:5101/api/v1/$endpoint" @{email=$config."${role}Email";password=$config."${role}Password";displayName="Demo $role"} $headers }
  catch { if ([int]$_.Exception.Response.StatusCode -ne 409) { throw } }
}
$values = @(
  @{key='identityUrl';value='http://127.0.0.1:5101';enabled=$true},
  @{key='inventoryUrl';value='http://127.0.0.1:5102';enabled=$true},
  @{key='salesUrl';value='http://127.0.0.1:5103';enabled=$true}
)
foreach ($role in @('Owner','Staff','Customer')) {
  $key = $role.ToLowerInvariant()
  $values += @{key="${key}Email";value=$config."${role}Email";enabled=$true}
  $values += @{key="${key}Password";value=$config."${role}Password";enabled=$true;type='secret'}
}
$environmentPath = "$root/.local/HypermarketHub.$($Profile.ToLowerInvariant()).postman_environment.json"
@{name="HypermarketHub $Profile Private";values=$values;_postman_variable_scope='environment'} | ConvertTo-Json -Depth 8 | Set-Content $environmentPath
Write-Host "Demo accounts are ready. Import the collection and $environmentPath into Postman. Never commit this environment."
