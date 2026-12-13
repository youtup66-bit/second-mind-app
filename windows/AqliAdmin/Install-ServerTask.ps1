[CmdletBinding()]
param(
  [string]$Root,
  [string]$ServerAddress,
  [string]$AdapterMac,
  [string]$DnsName = 'aqli-server.internal',
  [int]$HttpPort = 8081,
  [int]$HttpsPort = 8443,
  [switch]$FromApp
)

$ErrorActionPreference = 'Stop'
if ($FromApp) {
  [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
  $encodedSetupInput = [Console]::In.ReadToEnd()
  try {
    $setupJson = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encodedSetupInput.Trim()))
    $setupInput = $setupJson | ConvertFrom-Json
  } catch {
    throw 'تعذر قراءة بيانات الإعداد المرسلة من التطبيق.'
  }
  $encodedSetupInput = $null
  $setupJson = $null
  if (-not $setupInput) { throw 'لم تصل بيانات الإعداد من التطبيق.' }
}
$taskName = 'AqliSecond-Server'
function Test-CertificateAuthority($certificate) {
  if (-not $certificate) { return $false }
  $extension = $certificate.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.19' } | Select-Object -First 1
  if (-not $extension) { return $false }
  $constraints = [Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new(
    $extension, $extension.Critical
  )
  return $constraints.CertificateAuthority
}
function Test-CertificateSignedByAuthority($certificate, $authority) {
  if (-not $certificate -or -not $authority -or
      $authority.NotBefore -gt (Get-Date) -or $authority.NotAfter -le (Get-Date) -or
      $authority.Subject -ne $authority.Issuer -or
      -not (Test-CertificateAuthority $authority) -or
      $certificate.Issuer -ne $authority.Subject) {
    return $false
  }
  $chain = [Security.Cryptography.X509Certificates.X509Chain]::new()
  try {
    $chain.ChainPolicy.RevocationMode = [Security.Cryptography.X509Certificates.X509RevocationMode]::NoCheck
    $chain.ChainPolicy.VerificationFlags = [Security.Cryptography.X509Certificates.X509VerificationFlags]::AllowUnknownCertificateAuthority
    $null = $chain.ChainPolicy.ExtraStore.Add($authority)
    if (-not $chain.Build($certificate)) { return $false }
    $chainRoot = $chain.ChainElements[$chain.ChainElements.Count - 1].Certificate
    return $chainRoot.Thumbprint -eq $authority.Thumbprint
  } finally {
    $chain.Dispose()
  }
}
if (-not $Root) {
  $candidate = $PSScriptRoot
  while ($candidate -and -not (Test-Path -LiteralPath (Join-Path $candidate 'server\server.js'))) {
    $parent = Split-Path -Parent $candidate
    if ($parent -eq $candidate) { $candidate = $null } else { $candidate = $parent }
  }
  if (-not $candidate) { throw 'تعذر العثور على مجلد المشروع الذي يحتوي server\server.js.' }
  $Root = $candidate
}
$Root = [IO.Path]::GetFullPath($Root)
$node = Get-Command node.exe -ErrorAction Stop | Select-Object -First 1
$pfxPath = Join-Path $Root 'server\certs\server.pfx'
$cerPath = Join-Path $Root 'server\certs\aqli-ca.cer'
if (-not $ServerAddress) {
  $route = Get-NetRoute -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue |
    Sort-Object RouteMetric | Select-Object -First 1
  if ($route) {
    $ServerAddress = Get-NetIPAddress -InterfaceIndex $route.InterfaceIndex -AddressFamily IPv4 -AddressState Preferred |
      Where-Object { -not $_.IPAddress.StartsWith('169.254.') } |
      Select-Object -First 1 -ExpandProperty IPAddress
  }
}
$parsedAddress = $null
if (-not [Net.IPAddress]::TryParse($ServerAddress, [ref]$parsedAddress) -or
    $parsedAddress.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or
    [Net.IPAddress]::IsLoopback($parsedAddress) -or $ServerAddress.StartsWith('169.254.')) {
  throw 'عنوان الخادم غير صالح. اختر بطاقة شبكة تعرض IPv4 صالحاً من شاشة التطبيق.'
}
$firstOctet = $parsedAddress.GetAddressBytes()[0]
if ($parsedAddress.Equals([Net.IPAddress]::Any) -or $firstOctet -eq 0 -or $firstOctet -ge 224) {
  throw 'عنوان الخادم يجب أن يكون عنوان IPv4 صالحاً لجهاز، وليس عنوان شبكة أو بث.'
}
$ServerAddress = $parsedAddress.ToString()
$normalizedMac = if ($AdapterMac) { $AdapterMac.Replace(':', '').Replace('-', '').ToUpperInvariant() } else { '' }
if ($normalizedMac -and $normalizedMac -notmatch '^[0-9A-F]{12}$') {
  throw 'عنوان MAC غير صالح.'
}
$adapters = Get-NetAdapter -ErrorAction Stop
if ($normalizedMac) {
  $adapter = $adapters | Where-Object {
    $_.MacAddress -and $_.MacAddress.Replace('-', '').Replace(':', '').ToUpperInvariant() -eq $normalizedMac
  } | Select-Object -First 1
} else {
  $adapter = $adapters | Where-Object { $_.Status -eq 'Up' } |
    Where-Object {
      $interfaceIndex = $_.ifIndex
      Get-NetIPAddress -InterfaceIndex $interfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
        Where-Object { $_.IPAddress -eq $ServerAddress }
    } | Select-Object -First 1
}
if (-not $adapter) {
  if ($normalizedMac) { throw "لم يعثر Windows على بطاقة الشبكة ذات MAC $AdapterMac." }
  throw "لم يعثر Windows على بطاقة شبكة متصلة تحمل العنوان $ServerAddress."
}
$ipInterface = Get-NetIPInterface -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -ErrorAction Stop
# العنوان الثابت (Static) هو الأنسب للخادم. مع DHCP قد يتغير العنوان فتتوقف الشهادة عن مطابقته.
if ($ipInterface.Dhcp -eq 'Enabled') {
  Write-Warning "البطاقة على DHCP: احجز العنوان $ServerAddress لهذا الكمبيوتر في الراوتر، أو اضبطه Static من صفحة الشبكة، حتى لا يتغير وتتوقف الشهادة عن مطابقته."
}
$assignedAddress = Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue |
  Where-Object { $_.IPAddress -eq $ServerAddress } | Select-Object -First 1
if (-not $assignedAddress) {
  throw "العنوان $ServerAddress غير مسند إلى بطاقة الشبكة المختارة. جدّد DHCP ثم اضغط «تحديث»."
}
$AdapterMac = $adapter.MacAddress.Replace('-', ':').ToUpperInvariant()
$dnsPattern = '^(?=.{1,253}$)(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)(?:\.(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?))+$'
if ([string]::IsNullOrWhiteSpace($DnsName) -or $DnsName -notmatch $dnsPattern) {
  throw 'أدخل اسم DNS داخليًا كاملاً وصالحًا، مثل aqli-server.internal.'
}
$DnsName = $DnsName.ToLowerInvariant()
$localAddresses = Get-NetIPAddress -AddressFamily IPv4 -AddressState Preferred -ErrorAction SilentlyContinue |
  Where-Object { -not $_.IPAddress.StartsWith('169.254.') -and $_.IPAddress -ne '127.0.0.1' } |
  Select-Object -ExpandProperty IPAddress
if ($ServerAddress -notin $localAddresses) {
  Write-Warning "العنوان $ServerAddress غير مضبوط حالياً على هذا الكمبيوتر. لا تكمل إلا إذا حجزته له في الراوتر وستضبطه على الكمبيوتر."
  if ($FromApp) {
    throw 'عنوان الخادم المحدد غير مسند حالياً إلى هذا الكمبيوتر.'
  }
  if ((Read-Host 'اكتب نعم للمتابعة باستخدام هذا العنوان') -ne 'نعم') {
    throw 'أُلغي الإعداد؛ أدخل عنوان الكمبيوتر الحالي أو اضبط العنوان المحجوز أولاً.'
  }
}
$resolvedAddresses = @()
try {
  $resolvedAddresses = [Net.Dns]::GetHostAddresses($DnsName) |
    Where-Object { $_.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork } |
    ForEach-Object { $_.ToString() }
} catch [Net.Sockets.SocketException] {
  $resolvedAddresses = @()
}
if ($ServerAddress -notin $resolvedAddresses) {
  Write-Warning "اسم DNS $DnsName لا يحل حالياً إلى $ServerAddress. أنشئ سجل A بهذا الربط في DNS الداخلي قبل تجربة الأجهزة."
}

if ($HttpPort -lt 1 -or $HttpPort -gt 65535 -or $HttpsPort -lt 1 -or $HttpsPort -gt 65535 -or $HttpPort -eq $HttpsPort) {
  throw 'يجب أن يكون المنفذان مختلفين، وكل منهما بين 1 و65535.'
}

$pfxPassword = if ($FromApp) {
  ConvertTo-SecureString ([string]$setupInput.pfxPassword) -AsPlainText -Force
} else {
  Read-Host 'أدخل كلمة مرور ملف PFX' -AsSecureString
}
if ($FromApp) { $setupInput.pfxPassword = $null }
# شرط الطول (12 حرفاً) يخص الشهادة الجديدة فقط؛ الشهادة الموجودة تُفتح بكلمة مرورها الأصلية أياً كان طولها
if (-not $pfxPassword -or $pfxPassword.Length -eq 0) {
  throw 'أدخل كلمة مرور ملف PFX.'
}
$certificateNeedsCreation = -not (Test-Path -LiteralPath $pfxPath -PathType Leaf)
if (-not $certificateNeedsCreation) {
  try {
    $pfxData = Get-PfxData -FilePath $pfxPath -Password $pfxPassword
  } catch {
    $pfxError = $_.Exception
    $pfxErrorText = $pfxError.Message
    while ($pfxError.InnerException) {
      $pfxError = $pfxError.InnerException
      $pfxErrorText += ' ' + $pfxError.Message
    }
    # Windows reports an explicitly incorrect PFX password as ERROR_INVALID_PASSWORD
    # (HRESULT_FROM_WIN32(86)); message matching covers localized/provider variants.
    $wrongPassword = ($pfxError.HResult -eq -2147024810) -or
      ($pfxErrorText -match '(?i)(password.{0,30}(incorrect|invalid|not correct)|incorrect.{0,20}password|wrong password|network password is not correct|كلمة\s*(المرور|مرور|السر).{0,30}(غير صحيحة|غير صحيحه|خاطئة|خطأ))')
    if ($wrongPassword) {
      throw 'كلمة مرور ملف PFX غير صحيحة. تحقق من كلمة المرور الأصلية؛ لم تُعدّل الشهادة.'
    }
    throw "ملف PFX غير صالح أو تالف ولا يمكن قراءته: $pfxPath. لم تُعدّل الشهادة."
  }
  $certificate = $pfxData.EndEntityCertificates | Select-Object -First 1
  if (-not $certificate -or $certificate.NotAfter -le (Get-Date)) {
    throw 'ملف PFX لا يحتوي شهادة خادم صالحة وغير منتهية.'
  }
  $sanExtension = $certificate.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.17' } | Select-Object -First 1
  $sanText = if ($sanExtension) { $sanExtension.Format($false) } else { '' }
  $addressPattern = '(?<![0-9.])' + [regex]::Escape($ServerAddress) + '(?![0-9.])'
  $dnsNamePattern = '(?i)(?<![A-Za-z0-9.-])' + [regex]::Escape($DnsName) + '(?![A-Za-z0-9.-])'
  $reissueReasons = @()
  if ($sanText -notmatch $addressPattern -or $sanText -notmatch $dnsNamePattern) {
    $reissueReasons += "الشهادة الحالية صادرة لغير العنوان $ServerAddress أو الاسم $DnsName (المسجّل فيها: $sanText)."
  }
  $caCertificate = if (Test-Path -LiteralPath $cerPath -PathType Leaf) {
    New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cerPath)
  } else { $null }
  if (-not (Test-CertificateSignedByAuthority $certificate $caCertificate)) {
    $reissueReasons += 'ملف الثقة aqli-ca.cer غير موجود أو ليس جهة CA التي وقّعت الشهادة.'
  }
  if ($reissueReasons.Count -gt 0) {
    if ($FromApp) {
      # لا نعيد الإصدار دون موافقة صريحة: نُرجع السبب للتطبيق برمز 3 ليسأل المدير
      if (-not $setupInput.confirmReissue) {
        foreach ($reason in $reissueReasons) { Write-Output "AQLI_REISSUE_REQUIRED: $reason" }
        exit 3
      }
    } else {
      $answer = Read-Host (($reissueReasons -join ' ') + ' إعادة الإصدار ستتطلب تثبيت ملف CA الجديد على كل الأجهزة. اكتب نعم للمتابعة')
      if ($answer -ne 'نعم') { throw 'أُلغي الإعداد للمحافظة على الشهادة الحالية.' }
    }
    $certificateNeedsCreation = $true
  }
}
if ($certificateNeedsCreation) {
  if ($pfxPassword.Length -lt 12) {
    throw 'لإصدار شهادة جديدة استخدم كلمة مرور PFX من 12 حرفاً على الأقل.'
  }
  # نحفظ الشهادة الحالية قبل الاستبدال حتى يمكن الرجوع إليها
  $existingCertFiles = @($pfxPath, $cerPath) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }
  if ($existingCertFiles.Count -gt 0) {
    $certBackup = Join-Path (Split-Path -Parent $pfxPath) ('backup-' + (Get-Date -Format 'yyyy-MM-dd_HH-mm-ss'))
    New-Item -ItemType Directory -Force -Path $certBackup | Out-Null
    $existingCertFiles | ForEach-Object { Copy-Item -LiteralPath $_ -Destination $certBackup -Force }
    Write-Output "نُسخت الشهادة السابقة إلى: $certBackup"
  }
  & (Join-Path $Root 'server\make-cert.ps1') -Ip $ServerAddress -DnsName $DnsName -Password $pfxPassword -Force
}
$pfxData = Get-PfxData -FilePath $pfxPath -Password $pfxPassword
$certificate = $pfxData.EndEntityCertificates | Select-Object -First 1
if (-not $certificate -or $certificate.NotAfter -le (Get-Date)) {
  throw 'تعذر التحقق من شهادة HTTPS بعد إنشائها.'
}
$caCertificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cerPath)
if (-not (Test-CertificateSignedByAuthority $certificate $caCertificate)) {
  throw 'شهادة HTTPS ليست موقعة من جهة الثقة CA الصالحة؛ لن يبدأ إعداد الخادم.'
}
$sanExtension = $certificate.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.17' } | Select-Object -First 1
$sanText = if ($sanExtension) { $sanExtension.Format($false) } else { '' }
if (-not $addressPattern) { $addressPattern = '(?<![0-9.])' + [regex]::Escape($ServerAddress) + '(?![0-9.])' }
if (-not $dnsNamePattern) { $dnsNamePattern = '(?i)(?<![A-Za-z0-9.-])' + [regex]::Escape($DnsName) + '(?![A-Za-z0-9.-])' }
if ($sanText -notmatch $addressPattern -or $sanText -notmatch $dnsNamePattern) {
  throw "الشهادة لا تحتوي عنوان الخادم $ServerAddress واسم DNS $DnsName."
}

$dataDefault = if ($env:AQLI_DATA) { [IO.Path]::GetFullPath($env:AQLI_DATA) } else { Join-Path $Root 'server\data' }
$dataPath = if ($FromApp) {
  if ([string]::IsNullOrWhiteSpace([string]$setupInput.dataPath)) { throw 'اختر مجلد بيانات الخادم في التطبيق.' }
  [IO.Path]::GetFullPath([string]$setupInput.dataPath)
} else {
  $dataAnswer = Read-Host "مجلد بيانات الخادم الحالي [$dataDefault]"
  if ([string]::IsNullOrWhiteSpace($dataAnswer)) { $dataDefault } else { [IO.Path]::GetFullPath($dataAnswer) }
}
$configDirectory = Join-Path $env:LOCALAPPDATA 'AqliSecond'
$configPath = Join-Path $configDirectory 'host-config.json'
$logDirectory = Join-Path $configDirectory 'logs'
$existingTask = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
$existingConfig = if (Test-Path -LiteralPath $configPath -PathType Leaf) {
  Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
} else { $null }
$firebaseProjectId = [string]$env:AQLI_PROJECT_ID
if ([string]::IsNullOrWhiteSpace($firebaseProjectId) -and $existingConfig) { $firebaseProjectId = [string]$existingConfig.firebaseProjectId }
if ([string]::IsNullOrWhiteSpace($firebaseProjectId)) { $firebaseProjectId = 'second-mind-dev-d0666' }
$sameRunningPorts = $existingTask -and $existingTask.State -eq 'Running' -and
  $existingConfig -and $existingConfig.httpPort -eq $HttpPort -and $existingConfig.httpsPort -eq $HttpsPort
if (-not $sameRunningPorts) {
  foreach ($port in @($HttpPort, $HttpsPort)) {
    $listener = $null
    try {
      $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $port)
      $listener.Start()
    } catch {
      throw "المنفذ $port مستخدم بالفعل. أوقف الخادم أو الخدمة القديمة قبل الإعداد لتجنب تشغيل خادمين على المنفذ نفسه."
    } finally {
      if ($listener) { $listener.Stop() }
    }
  }
}

New-Item -ItemType Directory -Force -Path $configDirectory, $logDirectory, $dataPath | Out-Null

if (-not (Test-Path -LiteralPath (Join-Path $dataPath 'admin.json') -PathType Leaf)) {
  $adminPassword = if ($FromApp) {
    ConvertTo-SecureString ([string]$setupInput.adminPassword) -AsPlainText -Force
  } else {
    Read-Host 'اختر كلمة مرور لوحة الإدارة (8 أحرف على الأقل)' -AsSecureString
  }
  if ($FromApp) { $setupInput.adminPassword = $null }
  if (-not $adminPassword -or $adminPassword.Length -lt 8) {
    throw 'كلمة مرور لوحة الإدارة غير صالحة.'
  }
  $adminPlainPassword = ([Management.Automation.PSCredential]::new('AqliAdmin', $adminPassword)).GetNetworkCredential().Password
  $adminStartInfo = New-Object Diagnostics.ProcessStartInfo
  $adminStartInfo.FileName = $node.Source
  $adminStartInfo.Arguments = 'server/server.js setadmin-stdin'
  $adminStartInfo.WorkingDirectory = $Root
  $adminStartInfo.UseShellExecute = $false
  $adminStartInfo.CreateNoWindow = $true
  $adminStartInfo.RedirectStandardInput = $true
  $adminStartInfo.RedirectStandardOutput = $true
  $adminStartInfo.RedirectStandardError = $true
  $adminStartInfo.EnvironmentVariables['AQLI_DATA'] = $dataPath
  $adminStartInfo.EnvironmentVariables['AQLI_HTTPS_ONLY'] = '0'
  $adminProcess = New-Object Diagnostics.Process
  $adminProcess.StartInfo = $adminStartInfo
  $null = $adminProcess.Start()
  $adminProcess.StandardInput.WriteLine($adminPlainPassword)
  $adminProcess.StandardInput.Close()
  $adminOutput = $adminProcess.StandardOutput.ReadToEnd()
  $adminError = $adminProcess.StandardError.ReadToEnd()
  $adminProcess.WaitForExit()
  $adminPlainPassword = $null
  $adminPassword = $null
  if ($adminProcess.ExitCode -ne 0) {
    throw "تعذر إعداد كلمة مرور لوحة الإدارة: $adminError"
  }
  Write-Host $adminOutput.Trim()
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$directoryAcl = New-Object Security.AccessControl.DirectorySecurity
$directoryAcl.SetAccessRuleProtection($true, $false)
$directoryRule = New-Object Security.AccessControl.FileSystemAccessRule(
  $identity,
  [Security.AccessControl.FileSystemRights]::FullControl,
  [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit',
  [Security.AccessControl.PropagationFlags]::None,
  [Security.AccessControl.AccessControlType]::Allow
)
$directoryAcl.AddAccessRule($directoryRule)
Set-Acl -LiteralPath $configDirectory -AclObject $directoryAcl

$config = @{
  root = [IO.Path]::GetFullPath($Root)
  nodePath = $node.Source
  serverAddress = $ServerAddress
  adapterMac = $AdapterMac
  dnsName = $DnsName
  httpPort = $HttpPort
  httpsPort = $HttpsPort
  pfxPath = $pfxPath
  encryptedPfxPassword = ConvertFrom-SecureString $pfxPassword
  firebaseProjectId = $firebaseProjectId
  dataPath = $dataPath
  logDirectory = $logDirectory
}

if ($existingTask -and $existingTask.State -eq 'Running') {
  if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
    throw 'مهمة الخادم تعمل لكن إعداداتها السابقة غير موجودة؛ أوقف المهمة من «جدولة المهام» قبل إعادة الإعداد.'
  }
  Set-Content -LiteralPath ($configPath + '.stop') -Value 'stop' -Encoding ASCII
  $stopDeadline = (Get-Date).AddSeconds(20)
  do {
    Start-Sleep -Seconds 1
    $existingTask = Get-ScheduledTask -TaskName $taskName
  } while ($existingTask.State -eq 'Running' -and (Get-Date) -lt $stopDeadline)
  if ($existingTask.State -eq 'Running') { throw 'تعذر إيقاف المهمة الحالية لإعادة إعدادها.' }
}

$config | ConvertTo-Json | Set-Content -LiteralPath $configPath -Encoding UTF8

$supervisor = Join-Path $PSScriptRoot 'Host-Server.ps1'
$startScript = Join-Path $PSScriptRoot 'Start-ServerTask.ps1'
$stopScript = Join-Path $PSScriptRoot 'Stop-ServerTask.ps1'
$powerShell = Join-Path $PSHOME 'powershell.exe'
$arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File "{0}" -ConfigPath "{1}"' -f $supervisor, $configPath
$action = New-ScheduledTaskAction -Execute $powerShell -Argument $arguments -WorkingDirectory $Root
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $identity
$principal = New-ScheduledTaskPrincipal -UserId $identity -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit ([TimeSpan]::Zero) `
  -MultipleInstances IgnoreNew -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description 'تشغيل خادم عقلي الثاني بأمان بعد تسجيل دخول مستخدم Windows' -Force | Out-Null

Remove-Item -LiteralPath ($configPath + '.stop') -Force -ErrorAction SilentlyContinue
Start-ScheduledTask -TaskName $taskName
$healthUrl = "http://127.0.0.1:$HttpPort/health"
$healthDeadline = (Get-Date).AddSeconds(30)
$serverReady = $false
while ((Get-Date) -lt $healthDeadline) {
  try {
    $healthResponse = Invoke-WebRequest -Uri $healthUrl -UseBasicParsing -TimeoutSec 2
    if ($healthResponse.StatusCode -eq 200) { $serverReady = $true; break }
  } catch {
    Start-Sleep -Seconds 1
  }
}
if (-not $serverReady) { throw "لم يستجب الخادم بعد الإعداد. راجع سجلات الخدمة في $logDirectory" }
Write-Host "تم إعداد الخادم ليبدأ بعد تسجيل دخول هذا الحساب: $identity"
Write-Host "لوحة الإدارة المحلية: http://127.0.0.1:$HttpPort"
Write-Host "اتصال الأجهزة: https://$ServerAddress`:$HttpsPort"
Write-Host "عنوان DNS الداخلي: https://$DnsName`:$HttpsPort"
Write-Host "حجز DHCP في الراوتر: MAC $AdapterMac -> $ServerAddress"
Write-Host "سجل A في DNS الداخلي: $DnsName -> $ServerAddress"
Write-Host "تثبيت شهادة الثقة على الأجهزة من: $cerPath"
Write-Host "لإيقافه أو تشغيله يدوياً استخدم: $stopScript أو $startScript"
