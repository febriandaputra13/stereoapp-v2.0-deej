param(
    [string]$CompilerPath = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not (Test-Path -LiteralPath $CompilerPath)) { throw "C# compiler not found: $CompilerPath" }
$src = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' -File | ForEach-Object FullName)
$out = Join-Path $root 'StereoApp.exe'
$icon = Join-Path $root 'assets\StereoApp.ico'
& $CompilerPath /nologo /target:winexe /optimize+ /platform:anycpu /out:$out /win32icon:$icon /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll $src
if ($LASTEXITCODE -ne 0) { throw "Build failed with compiler exit code $LASTEXITCODE" }
Write-Host "Built $out"
