param([Parameter(Mandatory=$true)][string]$WorkDir)
$ErrorActionPreference = 'Stop'
$testRoot = [System.IO.Path]::GetFullPath($WorkDir)
if (Test-Path -LiteralPath $testRoot) {
    if (Get-ChildItem -LiteralPath $testRoot -Force | Select-Object -First 1) { throw 'Usá una carpeta de trabajo vacía para las pruebas.' }
} else { New-Item -ItemType Directory -Path $testRoot | Out-Null }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$blocker = Join-Path $testRoot 'Blocker.cs'
'class Blocker { static void Main() { System.Console.ReadLine(); } }' | Set-Content -Encoding UTF8 -LiteralPath $blocker
& $compiler /nologo /target:exe /platform:x86 "/out:$testRoot\LeagueClient.exe" $blocker
if ($LASTEXITCODE -ne 0) { throw 'Falló la compilación del proceso ficticio.' }
& $compiler /nologo /target:exe /platform:x86 /optimize+ "/out:$testRoot\Tests.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll /reference:System.Security.dll /reference:System.Web.Extensions.dll "$PSScriptRoot\Storage.cs" "$PSScriptRoot\WindowsIntegration.cs" "$PSScriptRoot\Switcher.cs" "$PSScriptRoot\LeagueStats.cs" "$PSScriptRoot\Tests.cs.txt"
if ($LASTEXITCODE -ne 0) { throw 'Falló la compilación de pruebas.' }
& "$testRoot\Tests.exe" $testRoot
if ($LASTEXITCODE -ne 0) { throw 'Falló una prueba. Revisá la salida.' }
