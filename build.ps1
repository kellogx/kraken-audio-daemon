$ErrorActionPreference = 'Stop'

$source = Join-Path $PSScriptRoot 'KrakenAudioDaemon.cs'
$output = Join-Path $PSScriptRoot 'KrakenAudioDaemon.exe'
$iconPath = Join-Path $PSScriptRoot 'assets\app.ico'

$cscCandidates = @(
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
    'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
)

$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    Write-Error 'Could not find .NET Framework 4.x csc.exe.'
    exit 1
}

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/warn:4',
    '/r:System.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    "/out:$output"
)

if (Test-Path $iconPath) {
    $cscArgs += "/win32icon:$iconPath"
}

$cscArgs += $source

Write-Host "Compiling with $csc ..."
& $csc @cscArgs

if ($LASTEXITCODE -ne 0) {
    Write-Error "Compilation failed with exit code $LASTEXITCODE."
    exit $LASTEXITCODE
}

Write-Host "Built: $output"
