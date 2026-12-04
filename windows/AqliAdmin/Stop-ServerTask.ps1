[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$taskName = 'AqliSecond-Server'
$configPath = Join-Path $env:LOCALAPPDATA 'AqliSecond\host-config.json'
if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
  throw 'لم يتم تثبيت مهمة الخادم. شغّل Install-ServerTask.ps1 أولاً.'
}
$task = Get-ScheduledTask -TaskName $taskName -ErrorAction Stop
if ($task.State -ne 'Running') {
  Write-Host 'خادم المؤسسة متوقف بالفعل.'
  exit 0
}

Set-Content -LiteralPath ($configPath + '.stop') -Value 'stop' -Encoding ASCII
$deadline = (Get-Date).AddSeconds(20)
while ((Get-Date) -lt $deadline) {
  Start-Sleep -Seconds 1
  $task = Get-ScheduledTask -TaskName $taskName
  if ($task.State -ne 'Running') {
    Write-Host 'تم إيقاف خادم المؤسسة.'
    exit 0
  }
}
throw 'لم يتوقف الخادم خلال المهلة. افحص سجل المشرف قبل المحاولة مجدداً.'
