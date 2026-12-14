$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw "Could not find .NET Framework 4.x C# compiler (csc.exe)."
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$outExe = Join-Path $root "iPhoner.exe"
$outConfig = Join-Path $root "iPhoner.exe.config"
$manifest = Join-Path $root "src\app.manifest"
$appConfig = Join-Path $root "src\app.config"
$sources = Get-ChildItem (Join-Path $root "src") -Filter "*.cs" | ForEach-Object { $_.FullName }

Write-Host "Building iPhoner.exe with $csc..."
& $csc `
    /nologo `
    /target:winexe `
    /platform:anycpu `
    /optimize+ `
    /warn:4 `
    "/win32manifest:$manifest" `
    /out:$outExe `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

Copy-Item $appConfig $outConfig -Force

$info = Get-Item $outExe
Write-Host ("Built successfully: {0} ({1:N0} bytes)" -f $info.FullName, $info.Length)
