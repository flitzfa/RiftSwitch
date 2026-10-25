$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'No se encontró el compilador de .NET Framework de Windows.' }
$output = Join-Path $PSScriptRoot '..\RiftSwitch.exe'
$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter *.cs | ForEach-Object { $_.FullName }
# Tipografías de la marca (SIL OFL) embebidas en el ejecutable.
$fonts = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'fonts') -Filter *.ttf | ForEach-Object { "/resource:$($_.FullName),fonts.$($_.Name)" }
& $compiler /nologo /target:winexe /platform:x86 /optimize+ /debug- /utf8output /warn:4 /warnaserror+ "/out:$output" "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$PSScriptRoot\rift.ico" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll /reference:System.Security.dll /reference:System.Web.Extensions.dll $fonts $sources
if ($LASTEXITCODE -ne 0) { throw 'Falló la compilación.' }
Get-Item -LiteralPath $output | Select-Object FullName,Length
