param(
    [string]$Out = "DeskPulse.exe",
    [switch]$Run
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root "src"
$iconPath = Join-Path $root "DeskPulse.ico"
$outPath = if ([System.IO.Path]::IsPathRooted($Out)) { $Out } else { Join-Path $root $Out }

if (-not (Test-Path $srcDir)) {
    throw "Source directory not found: $srcDir"
}

$cscCandidates = @(
    "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)
$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    throw "Could not find .NET Framework 4.x csc.exe."
}

$csFiles = Get-ChildItem -Path $srcDir -Filter "*.cs" -Recurse |
    Sort-Object FullName |
    ForEach-Object { $_.FullName }

if ($csFiles.Count -eq 0) {
    throw "No .cs files found under $srcDir"
}

Write-Host "Building $($csFiles.Count) source files -> $outPath"

$args = @(
    "/nologo",
    "/warn:4",
    "/warnaserror",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/r:System.Windows.Forms.dll",
    "/r:System.Drawing.dll",
    "/r:System.Web.Extensions.dll",
    "/out:$outPath"
)

if (Test-Path $iconPath) {
    $args += "/win32icon:$iconPath"
}

$args += $csFiles

& $csc @args
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$size = (Get-Item $outPath).Length
Write-Host ("Build succeeded: {0} ({1:N0} bytes)" -f $outPath, $size)

if ($Run) {
    Start-Process "explorer.exe" -ArgumentList $outPath
}
