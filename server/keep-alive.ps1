# يشغّل خادم عقلي الثاني ويعيد تشغيله تلقائياً إن توقف (بعد التحديث من اللوحة مثلاً).
# يُشغَّل من مهمة الجدولة aqli-dev. الإعدادات المحلية (المنفذ، الشهادة، مسار البيانات) في run-dev.cmd أو run-main.cmd.
param([string]$Cmd)
$ErrorActionPreference = 'Continue'
while ($true) {
  if ($Cmd) { & cmd.exe /c $Cmd } else { Write-Host 'لا أمر تشغيل'; exit 1 }
  # الخادم توقف (تحديث أو خطأ): ننتظر ثانيتين ثم نعيد التشغيل
  Start-Sleep -Seconds 2
}
