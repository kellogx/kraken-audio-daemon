# Kraken Audio Daemon

[![Latest Release](https://img.shields.io/github/v/release/kellogx/kraken-audio-daemon?style=flat-square&color=44d62c)](https://github.com/kellogx/kraken-audio-daemon/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue?style=flat-square)](LICENSE)
[![Platform: Windows 10/11](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078d4?style=flat-square)](#requirements)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-Buy%20me%20a%20coffee-FF5E5B?style=flat-square&logo=ko-fi&logoColor=white)](https://ko-fi.com/kellogx)

A lightweight (~42 KB), zero-dependency Windows system tray tool I built so the **Razer Kraken V3 Pro** wireless dongle automatically switches your default Windows playback and recording devices and shows live battery status — completely without Razer Synapse.

## Why This Exists

The Razer Kraken V3 Pro wireless USB dongle stays permanently registered as an active audio endpoint in Windows even when the headset itself is powered off. As a result:

- Windows never automatically switches back to your speakers when you turn the headset off.
- If you shut down or sleep your PC while using the headset and boot back up with the headset off, Windows stays stuck routing audio to the silent dongle.
- Keeping Razer Synapse running just to monitor battery percentage or manage audio output adds unnecessary bloat.

`KrakenAudioDaemon` talks directly to the dongle over USB CDC serial to check the headset's real power and battery state, and switches Windows' Console, Multimedia, and Communications endpoints via CoreAudio (`IPolicyConfig`).

## Quick Start

### Option 1 — Windows Installer (Recommended)

1. Download **`KrakenAudioDaemon-v...-Setup.exe`** from the [**Latest Release**](https://github.com/kellogx/kraken-audio-daemon/releases/latest).
2. Run the installer — it installs per-user to `%LOCALAPPDATA%\Programs\KrakenAudioDaemon` with no admin rights required, enables **Start with Windows**, and registers clean uninstall in Windows Settings.
3. Right-click the headset icon in the system tray to pick your **Fallback Speakers** / **Fallback Microphone** if needed (on first launch it automatically detects your current speakers on any Windows language).

### Option 2 — Portable (No Install)

1. Download **`KrakenAudioDaemon.exe`** (or the portable `.zip`) from the [**Latest Release**](https://github.com/kellogx/kraken-audio-daemon/releases/latest) and place it in a permanent folder (avoid running permanently from `Downloads`).
2. Double-click to run, then right-click the system tray icon to pick your fallback devices and check **Start with Windows**.

No admin rights and no Razer Synapse required.

### About Windows SmartScreen

Because this is a free, community open-source tool without a paid code-signing certificate, Windows SmartScreen may show *"Windows protected your PC"* on the first launch. To verify the files yourself:

- Both the installer and standalone `.exe` are compiled transparently on GitHub's `windows-latest` runners by [`.github/workflows/release.yml`](.github/workflows/release.yml) from the single C# source file (`KrakenAudioDaemon.cs`), with checksums published in `SHA256SUMS.txt`.
- Or compile it locally in 2 seconds with stock Windows `.NET Framework 4.x` (`.\build.ps1`).

## Features

- **Zero-config first run** — automatically detects your non-headset default playback device on any Windows locale.
- **System tray device picker** — pick **Fallback Speakers** and **Fallback Microphone** right from the tray menu (saved immediately, takes effect on the spot if the headset is off).
- **Color-coded battery indicator & low-battery alert** — green (>30%), amber (16–30%), red (≤15%), grey (off / no dongle), plus a one-time Windows notification when battery drops below your threshold (default `15%`).
- **Start with Windows toggle** — enables or disables auto-start via your user Registry Run key (`HKCU\...\Run`) with no administrator privileges needed.
- **Startup & sleep-resume recovery** — if Windows boots or wakes from sleep with audio still stuck on the Kraken while the headset is off, it automatically switches back to your fallback devices (leaving any other manually chosen device untouched).
- **Portable & safe** — keeps `config.ini` and `daemon.log` beside the `.exe` when writable, or automatically falls back to `%LOCALAPPDATA%\KrakenAudioDaemon` if placed in a read-only folder.
- **Single-file C# binary** — compiles with built-in Windows `.NET Framework 4.x` (`csc.exe`), producing a tiny ~42 KB executable with zero NuGet packages or external runtimes.

## How It Works

1. **Dongle Discovery:** Scans `HKLM\HARDWARE\DEVICEMAP\SERIALCOMM` and matches active COM ports against the Razer Kraken V3 Pro USB serial interface (`USB\VID_1532&PID_052C&MI_04`).
2. **Serial Polling (9600 baud, 8N1):** Sends a 28-byte status query packet (`01 F3 FF 18 02 20 24` + zero-padded bytes) and parses the 14-byte response frame for online state, charging bit, signal strength, and battery percentage.
3. **Audio Endpoint Switching:** Uses Windows CoreAudio (`IMMDeviceEnumerator` + `IPolicyConfig`) to set default Playback and Recording devices across all three roles (`eConsole`, `eMultimedia`, `eCommunications`). When switching to fallback devices, your headset substring is always excluded automatically.

## Requirements

- Windows 10 or Windows 11
- Razer Kraken V3 Pro wireless USB dongle
- Built-in `.NET Framework 4.x` (preinstalled on Windows 10/11)

## Build from Source / Advanced

```powershell
git clone https://github.com/kellogx/kraken-audio-daemon.git
cd kraken-audio-daemon

# Build KrakenAudioDaemon.exe using built-in csc.exe (zero external dependencies)
.\build.ps1

# Optional: inspect active Windows audio endpoints and current [DEFAULT] devices
.\KrakenAudioDaemon.exe --list-devices

# Optional: register a logon Scheduled Task instead of using the tray toggle
.\install.ps1
```

### Configuration (`config.ini`)

Most users never need to touch `config.ini` — the tray menu manages fallback devices for you. If you want fine-grained control, right-click the tray icon → **Advanced** → **Edit Config**:

| Key | Default | Description |
| --- | --- | --- |
| `HeadsetPlaybackMatch` | `Razer Kraken V3 Pro` | Substring matching your headset playback endpoint. |
| `HeadsetCaptureMatch` | `Razer Kraken V3 Pro` | Substring matching your headset microphone endpoint. |
| `FallbackPlaybackMatch` | *(auto-detected)* | Substring matching the playback device to switch to when the headset is off. |
| `FallbackPlaybackExclude` | *(empty on auto-detect)* | Optional substring to exclude from fallback playback matching (headset substring is always excluded). |
| `FallbackCaptureMatch` | *(empty)* | Optional substring matching the fallback microphone. Leave empty to leave the recording device unchanged on disconnect. |
| `PollIntervalMs` | `2500` | Polling interval in milliseconds (minimum `500`). |
| `MissesBeforeOff` | `2` | Consecutive failed/offline polls required before switching off or confirming startup-off state (minimum `1`). |
| `LowBatteryPercent` | `15` | Low-battery notification threshold (`1–99`, or `0` to disable). |

After editing manually, click **Advanced** → **Reload Config** — no restart needed.

## Troubleshooting

- **Check the log:** Right-click the tray icon → **Advanced** → **Open Log** (`daemon.log`, auto-rotates past 200 KB).
- **Tray shows `No Dongle`:** Confirm the Kraken V3 Pro wireless dongle is plugged in and listed as a COM port under `USB\VID_1532&PID_052C&MI_04` in Device Manager.
- **Fallback device logs `NOT FOUND`:** Open the tray menu and re-select your speakers/microphone under **Fallback Speakers** / **Fallback Microphone**, or run `.\KrakenAudioDaemon.exe --list-devices`.
- **Disable auto-start / uninstall:** If you used the installer, uninstall **Kraken Audio Daemon** from Windows **Settings → Installed Apps** (it stops the daemon and removes the startup entry automatically). For the portable `.exe`, uncheck **Start with Windows** in the tray menu and delete the `.exe` (or run `.\uninstall.ps1` if you installed via Scheduled Task).
- **Found a bug?** Open an issue using the [Bug Report template](.github/ISSUE_TEMPLATE/bug_report.yml).

## Support

If this saved you from Razer Synapse bloat or manual sound switching every day, feel free to buy me a coffee on [Ko-fi](https://ko-fi.com/kellogx) or leave a star on the repo — it helps a lot!

## License

[MIT](LICENSE)
