# إنشاء شهادة HTTPS داخلية لخادم عقلي الثاني (مرة واحدة).
# الاستعمال (PowerShell كمسؤول):  powershell -ExecutionPolicy Bypass -File server\make-cert.ps1 -Ip 192.168.2.250
# ينتج: server\certs\server.pfx (مفتاح الخادم) و server\certs\aqli-ca.cer (الشهادة التي تُثبَّت على الأجهزة)
param(
  [string]$Ip = '192.168.2.250',
  [string]$Password = 'aqli-tls-2026'
)
$dir = Join-Path $PSScriptRoot 'certs'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$san = "2.5.29.17={text}DNS=localhost&DNS=aqli.local&IPAddress=$Ip&IPAddress=127.0.0.1"
$cert = New-SelfSignedCertificate -Subject "CN=aqli-server" -TextExtension @($san) `
  -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddYears(3) -KeyExportPolicy Exportable `
  -KeyAlgorithm RSA -KeyLength 2048 -KeyUsage DigitalSignature,KeyEncipherment
$pw = ConvertTo-SecureString -String $Password -Force -AsPlainText
Export-PfxCertificate -Cert $cert -FilePath (Join-Path $dir 'server.pfx') -Password $pw | Out-Null
Export-Certificate -Cert $cert -FilePath (Join-Path $dir 'aqli-ca.cer') | Out-Null
Write-Host "تم إنشاء الشهادة في $dir"
Write-Host "شغّل الخادم بالمتغيرين: AQLI_PFX=$dir\server.pfx و AQLI_PFX_PASS=$Password"
