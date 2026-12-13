[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$ConfigPath)

$ErrorActionPreference = 'Stop'
$config = Get-Content -LiteralPath $ConfigPath -Raw | ConvertFrom-Json
foreach ($required in @('root', 'nodePath', 'httpPort', 'httpsPort', 'pfxPath', 'encryptedPfxPassword', 'dataPath', 'logDirectory')) {
  if (-not $config.$required) { throw "إعداد الخادم ناقص: $required" }
}
$config.dnsName = [string]$config.dnsName
$config.adapterMac = [string]$config.adapterMac
if (-not (Test-Path -LiteralPath $config.nodePath -PathType Leaf)) { throw "لم يعد Node.js موجوداً في: $($config.nodePath)" }
if (-not (Test-Path -LiteralPath $config.pfxPath -PathType Leaf)) { throw "ملف الشهادة غير موجود: $($config.pfxPath)" }
if (-not (Test-Path -LiteralPath (Join-Path $config.root 'server\server.js') -PathType Leaf)) {
  throw "ملف الخادم غير موجود في: $($config.root)"
}

$securePassword = ConvertTo-SecureString $config.encryptedPfxPassword
$pfxPassword = ([Management.Automation.PSCredential]::new('AqliServer', $securePassword)).GetNetworkCredential().Password
$env:PORT = [string]$config.httpPort
$env:HOST = '0.0.0.0'
$env:AQLI_HTTPS_PORT = [string]$config.httpsPort
$env:AQLI_HTTPS_ONLY = '1'
$env:AQLI_DNS_NAME = [string]$config.dnsName
$env:AQLI_ADAPTER_MAC = [string]$config.adapterMac
$env:AQLI_PROJECT_ID = if (-not [string]::IsNullOrWhiteSpace([string]$config.firebaseProjectId)) { [string]$config.firebaseProjectId } else { 'second-mind-dev-d0666' }
$env:AQLI_PFX = [string]$config.pfxPath
$env:AQLI_PFX_PASS = $pfxPassword
$env:AQLI_DATA = [string]$config.dataPath
$stopSignal = $ConfigPath + '.stop'
New-Item -ItemType Directory -Force -Path $config.logDirectory | Out-Null
Get-ChildItem -LiteralPath $config.logDirectory -File |
  Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-14) } |
  Remove-Item -Force
$failureCount = 0

while (-not (Test-Path -LiteralPath $stopSignal)) {
  $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
  $stdout = Join-Path $config.logDirectory "server-$stamp.log"
  $stderr = Join-Path $config.logDirectory "server-$stamp-error.log"
  $startedAt = Get-Date
  Add-Content -LiteralPath (Join-Path $config.logDirectory 'supervisor.log') -Value "[$(Get-Date -Format o)] بدء الخادم."

  $serverProcess = Start-Process -FilePath $config.nodePath -ArgumentList 'server/server.js' `
    -WorkingDirectory $config.root -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput $stdout -RedirectStandardError $stderr

  while (-not $serverProcess.HasExited) {
    if (Test-Path -LiteralPath $stopSignal) {
      if (-not $serverProcess.HasExited) { Stop-Process -Id $serverProcess.Id -Force }
      $serverProcess.WaitForExit()
      break
    }
    Start-Sleep -Seconds 1
    $serverProcess.Refresh()
  }

  if (Test-Path -LiteralPath $stopSignal) { break }
  $serverProcess.Refresh()
  if (((Get-Date) - $startedAt).TotalSeconds -ge 60) { $failureCount = 0 }
  $failureCount++
  $retryDelay = [int][Math]::Min(30, [Math]::Pow(2, [Math]::Min($failureCount, 5)))
  Add-Content -LiteralPath (Join-Path $config.logDirectory 'supervisor.log') `
    -Value "[$(Get-Date -Format o)] توقف الخادم برمز $($serverProcess.ExitCode)؛ ستتم إعادة المحاولة بعد $retryDelay ثانية."
  Start-Sleep -Seconds $retryDelay
}

Remove-Item -LiteralPath $stopSignal -Force -ErrorAction SilentlyContinue
Add-Content -LiteralPath (Join-Path $config.logDirectory 'supervisor.log') -Value "[$(Get-Date -Format o)] إيقاف المشرف."
