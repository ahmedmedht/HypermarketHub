$root = Split-Path $PSScriptRoot -Parent
$file = "$root/.local/processes.json"
if (!(Test-Path $file)) { return }
foreach ($entry in (Get-Content $file | ConvertFrom-Json)) {
    $process = Get-Process -Id $entry.Id -ErrorAction SilentlyContinue
    if ($process -and $process.StartTime.ToUniversalTime().Ticks.ToString() -eq $entry.StartedTicks) { Stop-Process -Id $entry.Id; $process.WaitForExit() }
}
Remove-Item -LiteralPath $file
