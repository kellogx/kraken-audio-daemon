# Kraken Audio Daemon

A tiny, zero-dependency Windows system tray daemon that monitors the **Razer Kraken V3 Pro** wireless USB dongle directly over USB CDC serial and automatically switches your default Windows playback and recording devices when the headset powers on or off.

## Why This Exists

The Razer Kraken V3 Pro wireless USB dongle stays permanently registered as an active audio endpoint in Windows even when the headset itself is powered off. As a result:

- Windows never automatically falls back to your speakers when you turn the headset off.
- If you shut down or sleep your PC while using the headset and boot back up with the headset off, Windows stays stuck routing audio to the silent dongle.
- Razer Synapse doesn't provide clean, reliable automatic audio endpoint switching without keeping a heavy background suite running.

`KrakenAudioDaemon` solves this by querying the dongle's real wireless power state directly and switching Windows' default Console, Multimedia, and Communications endpoints via CoreAudio (`IPolicyConfig`).

## Features

- **Direct USB CDC serial polling** — works completely independently of Razer Synapse.
- **Automatic playback & microphone switching** — switches to the Kraken when powered on and back to your configured fallback devices when powered off.
- **Startup & sleep-resume recovery** — if Windows boots or wakes from sleep with audio still stuck on the Kraken while the headset is off, the daemon automatically switches back to your fallback devices (leaving other manually chosen devices untouched).
- **System tray indicator** — green dot with battery percentage and charging status when online; grey dot when off or dongle is unplugged.
- **Tray menu controls** — manual switch to Kraken/Speakers, Pause Auto-Switch, Edit Config, Reload Config, Open Log, and Exit.
- **Single-file C# binary** — compiles with stock Windows `.NET Framework 4.x` (`csc.exe`), producing a ~20 KB executable with no Visual Studio, SDK, or NuGet packages required.

## How It Works

1. **Dongle Discovery:** Scans `HKLM\HARDWARE\DEVICEMAP\SERIALCOMM` and matches active COM ports against the Razer Kraken V3 Pro USB serial interface (`HKLM\SYSTEM\CurrentControlSet\Enum\USB\VID_1532&PID_052C&MI_04`).
2. **Serial Polling (9600 baud, 8N1):** Sends a 28-byte status query packet:
   - Header: `01 F3 FF 18 02 20 24` followed by zero-padded bytes (`0x00` checksum).
3. **Response Parsing:** Reads the 14-byte response frame starting with `04 0E ... F3 FF ... 20 24`:
   - Byte `i + 6 == 0x00` indicates the headset is online.
   - Byte `i + 10 & 0x04` indicates charging state.
   - Byte `i + 12` reports RF signal strength.
   - Byte `i + 13` reports battery percentage.
4. **Audio Endpoint Switching:** Uses Windows CoreAudio (`IMMDeviceEnumerator` + `IPolicyConfig`) to set default Playback and Recording devices across all three roles (`eConsole`, `eMultimedia`, `eCommunications`). When switching to fallback devices, the configured headset substring is always excluded so generic terms like `Speakers` won't accidentally match the headset itself.

## Requirements

- Windows 10 or Windows 11
- Razer Kraken V3 Pro wireless USB dongle
- Built-in `.NET Framework 4.x` (preinstalled on Windows 10/11)

## Quick Start

```powershell
git clone https://github.com/kellogx/kraken-audio-daemon.git
cd kraken-audio-daemon

# Build KrakenAudioDaemon.exe using built-in csc.exe
.\build.ps1

# List active Windows audio endpoints and see the current [DEFAULT] devices
.\KrakenAudioDaemon.exe --list-devices

# Copy template and configure your fallback device names
Copy-Item config.example.ini config.ini
notepad config.ini

# Register the logon Scheduled Task and start the daemon
.\install.ps1
```

If you run `.\install.ps1` directly, it will also build the executable if missing, seed `config.ini` from `config.example.ini`, and print your available audio devices automatically.

## Configuration

All settings live in `config.ini` next to `KrakenAudioDaemon.exe` (ignored by Git). Matching is case-insensitive substring matching against Windows audio endpoint friendly names.

| Key | Default | Description |
| --- | --- | --- |
| `HeadsetPlaybackMatch` | `Razer Kraken V3 Pro` | Substring matching your headset playback endpoint. |
| `HeadsetCaptureMatch` | `Razer Kraken V3 Pro` | Substring matching your headset microphone endpoint. |
| `FallbackPlaybackMatch` | `Speakers` | Substring matching the playback device to switch to when the headset is off. |
| `FallbackPlaybackExclude` | `Digital Output` | Optional substring to exclude from fallback playback matching (headset substring is always excluded automatically). |
| `FallbackCaptureMatch` | *(empty)* | Optional substring matching the fallback microphone. Leave empty to leave the recording device unchanged on disconnect. |
| `PollIntervalMs` | `2500` | Polling interval in milliseconds (minimum `500`). |
| `MissesBeforeOff` | `2` | Consecutive failed/offline polls required before switching off or confirming startup-off state (minimum `1`). |

After editing `config.ini`, right-click the tray icon and click **Reload Config** — no restart needed.

## Troubleshooting

- **Check the log:** Right-click the tray icon and select **Open Log** (writes to `daemon.log`, auto-rotates past 200 KB).
- **Tray shows `No Dongle`:** Confirm the Kraken V3 Pro wireless dongle is plugged in and enumerated as a COM port under `USB\VID_1532&PID_052C&MI_04` in Device Manager.
- **Fallback device logs `NOT FOUND`:** Run `.\KrakenAudioDaemon.exe --list-devices` and copy an exact unique substring into `config.ini`.
- **Wrong speaker matched (e.g., Digital Output / headset):** Make `FallbackPlaybackMatch` more specific or set `FallbackPlaybackExclude`.
- **Uninstall:** Run `.\uninstall.ps1` to stop the process and remove the `KrakenAudioDaemon` Scheduled Task (your `config.ini` and source files remain intact).

## License

[MIT](LICENSE)
