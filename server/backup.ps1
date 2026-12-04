# نسخ احتياطي لبيانات خادم عقلي الثاني (server\data).
# الاستعمال:   powershell -ExecutionPolicy Bypass -File server\backup.ps1
#              powershell -ExecutionPolicy Bypass -File server\backup.ps1 -Dest "E:\aqli-backups"
# يحفظ نسخة بالتاريخ والوقت في مجلد الوجهة، ويحتفظ بآخر عدد من النسخ فقط (الافتراضي 30).
param(
  [string]$Dest = "$HOME\Documents\aqli-backups",
  [int]$Keep = 30
)

# مسار البيانات: متغير AQLI_DATA إن وُجد (نسخة main)، وإلا server\data
$src = if ($env:AQLI_DATA) { $env:AQLI_DATA } else { Join-Path $PSScriptRoot 'data' }
if (-not (Test-Path $src)) {
  Write-Host "لا توجد بيانات بعد في $src، لا شيء للنسخ."
  exit 0
}

$stamp = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss'
$target = Join-Path $Dest $stamp
New-Item -ItemType Directory -Force -Path $target | Out-Null
Get-ChildItem -LiteralPath $src -Force |
  Where-Object { $_.Name -ne 'app-releases' } |
  Copy-Item -Destination $target -Recurse -Force

# نحذف النسخ الأقدم من الحد المسموح (المجلدات بالتاريخ تُرتب أبجدياً = زمنياً)
Get-ChildItem -Path $Dest -Directory | Sort-Object Name -Descending | Select-Object -Skip $Keep | Remove-Item -Recurse -Force

Write-Host "تم النسخ إلى $target"
