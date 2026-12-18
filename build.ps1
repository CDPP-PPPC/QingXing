$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $csc)) { throw '64-bit .NET Framework C# compiler unavailable.' }
New-Item -ItemType Directory -Path 'build' -Force | Out-Null
$sources = @('src\AssemblyInfo.cs','src\Battery.cs','src\PowerPlan.cs','src\Platform.cs','src\Session.cs')
$flags = @('/nologo','/codepage:65001','/optimize+','/platform:x64','/reference:System.Management.dll','/reference:System.ServiceProcess.dll','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll')
& $csc @flags /win32manifest:src\app.manifest /target:winexe /main:QingXing.Program /out:build\QingXing.exe @sources src\Main.cs
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
& $csc @flags /target:exe /main:QingXing.Tests /out:build\Check.exe @sources src\Tests.cs
if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
Write-Output 'Built build\QingXing.exe and build\Check.exe'
