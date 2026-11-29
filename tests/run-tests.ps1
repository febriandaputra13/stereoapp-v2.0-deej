param([string]$CompilerPath = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe")
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$testBin = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force $testBin | Out-Null
$testExe = Join-Path $testBin 'AudioRegression.exe'
$src = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' -File | ForEach-Object FullName)
& $CompilerPath /nologo /target:exe /main:SoundStage.AudioRegression /out:$testExe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll $src (Join-Path $PSScriptRoot 'AudioRegression.cs')
if ($LASTEXITCODE -ne 0) { throw 'Regression test build failed.' }
& $testExe
if ($LASTEXITCODE -ne 0) { throw 'Audio regression failed.' }
