$ErrorActionPreference = 'Stop'

$taskName = 'KrakenAudioDaemon'

if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
    Write-Host "Removed Scheduled Task '$taskName'."
} else {
    Write-Host "Scheduled Task '$taskName' was not registered."
}

$procs = Get-Process -Name 'KrakenAudioDaemon' -ErrorAction SilentlyContinue
if ($procs) {
    $procs | Stop-Process -Force
    Write-Host 'Stopped running KrakenAudioDaemon process.'
}
