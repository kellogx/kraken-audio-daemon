[CmdletBinding()]
param(
    [switch]$Rebuild
)

$ErrorActionPreference = 'Stop'

$taskName = 'KrakenAudioDaemon'
$exePath = Join-Path $PSScriptRoot 'KrakenAudioDaemon.exe'
$configPath = Join-Path $PSScriptRoot 'config.ini'
$exampleConfigPath = Join-Path $PSScriptRoot 'config.example.ini'
$buildScript = Join-Path $PSScriptRoot 'build.ps1'

if ($Rebuild -or -not (Test-Path $exePath)) {
    & $buildScript
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

if (-not (Test-Path $configPath)) {
    Copy-Item -Path $exampleConfigPath -Destination $configPath
    Write-Host "Created $configPath from config.example.ini."
    Write-Host ''
    & $exePath --list-devices
    Write-Host ''
    Write-Host "Edit $configPath if your preferred fallback device names differ, then right-click the tray icon and choose 'Reload Config'."
}

$currentUser = "$env:USERDOMAIN\$env:USERNAME"
$action = New-ScheduledTaskAction -Execute $exePath -WorkingDirectory $PSScriptRoot
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $currentUser
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -MultipleInstances IgnoreNew

Register-ScheduledTask `
    -TaskName $taskName `
    -Action $action `
    -Trigger $trigger `
    -Settings $settings `
    -User $currentUser `
    -RunLevel Limited `
    -Force | Out-Null

Start-ScheduledTask -TaskName $taskName
Write-Host "Registered and started Scheduled Task '$taskName' for $currentUser."
