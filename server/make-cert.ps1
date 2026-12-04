# إنشاء جهة ثقة داخلية وشهادة HTTPS لخادم عقلي الثاني.
# يمكن تمرير -Ip؛ وإلا يُكتشف عنوان IPv4 الافتراضي تلقائياً.
# استخدم -Force عند إعادة الإصدار فقط؛ سيحتاج كل جهاز إلى تثبيت ملف الثقة الجديد.
# ينتج server.pfx لشهادة الخادم ومفتاحها، وaqli-ca.cer للشهادة العامة التي تُثبَّت على الأجهزة.
# يبقى مفتاح جهة الثقة في مخزن شهادات مستخدم Windows الحالي ولا يُنسخ إلى الهاتف.
param(
  [string]$Ip,
  [string]$DnsName = 'aqli-server.internal',
  [switch]$Force,
  [Security.SecureString]$Password
)
$ErrorActionPreference = 'Stop'
if (-not $Ip) {
  $route = Get-NetRoute -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue |
    Sort-Object RouteMetric | Select-Object -First 1
  if ($route) {
    $Ip = Get-NetIPAddress -InterfaceIndex $route.InterfaceIndex -AddressFamily IPv4 -AddressState Preferred |
      Where-Object { -not $_.IPAddress.StartsWith('169.254.') } |
      Select-Object -First 1 -ExpandProperty IPAddress
  }
}
$parsedIp = $null
if (-not [Net.IPAddress]::TryParse($Ip, [ref]$parsedIp) -or
    $parsedIp.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or
    [Net.IPAddress]::IsLoopback($parsedIp) -or $Ip.StartsWith('169.254.')) {
  throw 'أدخل عنوان IPv4 صالحاً للخادم على الشبكة، مثل 192.168.0.114.'
}
$firstOctet = $parsedIp.GetAddressBytes()[0]
if ($parsedIp.Equals([Net.IPAddress]::Any) -or $firstOctet -eq 0 -or $firstOctet -ge 224) {
  throw 'عنوان الخادم يجب أن يكون عنوان IPv4 صالحاً لجهاز، وليس عنوان شبكة أو بث.'
}
$Ip = $parsedIp.ToString()
if ([string]::IsNullOrWhiteSpace($DnsName) -or $DnsName.Length -gt 253 -or
    $DnsName -notmatch '^(?=.{1,253}$)(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)(?:\.(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?))+$') {
  throw 'أدخل اسم DNS داخليًا كاملاً وصالحًا، مثل aqli-server.internal.'
}
$DnsName = $DnsName.ToLowerInvariant()
if (-not $Password) {
  $Password = Read-Host 'أدخل كلمة مرور قوية لملف الشهادة' -AsSecureString
}
if ($Password.Length -lt 12) {
  throw 'يجب أن تتكون كلمة مرور الشهادة من 12 حرفاً على الأقل.'
}
$dir = Join-Path $PSScriptRoot 'certs'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$pfxPath = Join-Path $dir 'server.pfx'
$cerPath = Join-Path $dir 'aqli-ca.cer'
if ((Test-Path -LiteralPath $pfxPath) -and -not $Force) {
  throw "ملف الشهادة موجود بالفعل: $pfxPath. استخدم -Force فقط عند إعادة إصدارها."
}
$caSubject = 'CN=AqliSecond-Internal-CA'
$caCert = Get-ChildItem Cert:\CurrentUser\My |
  Where-Object { $_.Subject -eq $caSubject -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) } |
  Select-Object -First 1
if ($caCert) {
  $caConstraintsExtension = $caCert.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.19' } | Select-Object -First 1
  if (-not $caConstraintsExtension) { $caCert = $null }
  else {
    $caConstraints = [Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new(
      $caConstraintsExtension, $caConstraintsExtension.Critical
    )
    if (-not $caConstraints.CertificateAuthority) { $caCert = $null }
  }
}
if (-not $caCert) {
  $caCert = New-SelfSignedCertificate -Type Custom -Subject $caSubject `
    -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddYears(10) `
    -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
    -KeyUsageProperty Sign -KeyUsage DigitalSignature,CertSign,CRLSign `
    -TextExtension @('2.5.29.19={critical}{text}ca=true&pathlength=0')
}
$caConstraintsExtension = $caCert.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.19' } | Select-Object -First 1
if (-not $caConstraintsExtension) { throw 'شهادة جهة الثقة لا تحتوي قيود CA.' }
$caConstraints = [Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new(
  $caConstraintsExtension, $caConstraintsExtension.Critical
)
if (-not $caConstraints.CertificateAuthority) { throw 'شهادة جهة الثقة ليست CA صالحة.' }

$san = "2.5.29.17={text}DNS=localhost&DNS=$DnsName&IPAddress=$Ip&IPAddress=127.0.0.1"
$serverCert = New-SelfSignedCertificate -Type Custom -Subject 'CN=aqli-server' -Signer $caCert `
  -TextExtension @($san, '2.5.29.37={text}1.3.6.1.5.5.7.3.1') `
  -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddYears(3) -KeyExportPolicy Exportable `
  -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 `
  -KeyUsageProperty Sign -KeyUsage DigitalSignature,KeyEncipherment
if ($serverCert.Issuer -ne $caCert.Subject) {
  throw 'تعذر إصدار شهادة الخادم من جهة الثقة الداخلية.'
}
Export-PfxCertificate -Cert $serverCert -FilePath $pfxPath -Password $Password -Force | Out-Null
Export-Certificate -Cert $caCert -FilePath $cerPath -Force | Out-Null
Write-Host "تم إنشاء الشهادة في $dir"
Write-Host "ملف الثقة العام للأجهزة: $cerPath"
Write-Host "شغّل مثبت خادم Windows واتبع التعليمات لإدخال كلمة مرور الشهادة بأمان."
