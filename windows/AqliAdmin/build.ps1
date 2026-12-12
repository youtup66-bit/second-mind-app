$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $compiler)) {
  throw 'C# compiler for .NET Framework 4.8 was not found.'
}
$output = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$references = @(
  'System.dll',
  'System.Core.dll',
  'System.Drawing.dll',
  'System.Net.Http.dll',
  'System.Windows.Forms.dll',
  'System.Web.Extensions.dll'
) | ForEach-Object { "/reference:$($_)" }
$arguments = @(
  '/nologo',
  '/codepage:65001',
  '/target:winexe',
  "/out:$(Join-Path $output 'AqliAdmin.exe')"
) + $references + @(
  (Join-Path $PSScriptRoot 'Program.cs'),
  (Join-Path $PSScriptRoot 'MainForm.cs')
)
& $compiler $arguments
if ($LASTEXITCODE -ne 0) { throw 'Windows administration app build failed.' }
Copy-Item (Join-Path $PSScriptRoot 'app.config') (Join-Path $output 'AqliAdmin.exe.config') -Force
Get-ChildItem -Path $PSScriptRoot -Filter '*-Server*.ps1' | Copy-Item -Destination $output -Force
Copy-Item (Join-Path $PSScriptRoot 'Set-NetworkAdapter.ps1') -Destination $output -Force
Write-Host "Build output: $(Join-Path $output 'AqliAdmin.exe')"
