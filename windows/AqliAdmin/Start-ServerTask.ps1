[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$taskName = 'AqliSecond-Server'
$configPath = Join-Path $env:LOCALAPPDATA 'AqliSecond\host-config.json'
if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
  throw 'لم يتم تثبيت مهمة الخادم. شغّل Install-ServerTask.ps1 أولاً.'
}
$task = Get-ScheduledTask -TaskName $taskName -ErrorAction Stop
Remove-Item -LiteralPath ($configPath + '.stop') -Force -ErrorAction SilentlyContinue
if ($task.State -ne 'Running') {
  Start-ScheduledTask -TaskName $taskName
}

$config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
$healthUrl = "http://127.0.0.1:$($config.httpPort)/health"
$deadline = (Get-Date).AddSeconds(30)
while ((Get-Date) -lt $deadline) {
  try {
    $response = Invoke-WebRequest -Uri $healthUrl -UseBasicParsing -TimeoutSec 2
    if ($response.StatusCode -eq 200) {
      Write-Host "خادم المؤسسة يعمل: $healthUrl"
      exit 0
    }
  } catch {
    Start-Sleep -Seconds 1
  }
}
throw "لم يستجب الخادم خلال 30 ثانية. راجع السجلات في $($config.logDirectory)"
