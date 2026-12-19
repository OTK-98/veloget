<div align="center">

<img src="assets/veloget-logo.svg" width="112" height="112" alt="VeloGet Logo" />

# VeloGet

**A fast, modern, dark-themed multi-stream download manager for Windows — built with .NET 10 WPF, ASP.NET Core, yt-dlp/FFmpeg, and a Chrome MV3 extension.**

[![CI](https://github.com/OTK-98/veloget/actions/workflows/ci.yml/badge.svg)](https://github.com/OTK-98/veloget/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/OTK-98/veloget?color=1D4A3F)](https://github.com/OTK-98/veloget/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-96E3C6.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6.svg)](#prerequisites)
[![Languages](https://img.shields.io/badge/Languages-12%20(incl.%20RTL)-1D4A3F.svg)](#localization)
[![Extension](https://img.shields.io/badge/Chrome-Manifest%20V3-4285F4.svg)](#chrome-extension-setup)

</div>

---

## Features

- **Parallel Multi-Stream Engine (`8–32` connections):** Probes HTTP/HTTPS range support, splits large files into parallel segments with `If-Match` / `ETag` integrity verification, streams parts directly to disk, and supports reliable **pause/resume across restarts**.
- **Media, 4K Video & Playlists (`yt-dlp` + `FFmpeg`):** Inspects available formats and resolutions (up to 4K), downloads and muxes **MP4 / MKV**, extracts **MP3 / M4A** audio, and handles **YouTube playlists & batch URLs** with a preferred quality preset.
- **Chrome Extension (Manifest V3):**
  - Captures browser downloads automatically (falls back cleanly to Chrome on failure or HTML responses).
  - Embeds a sleek **circular download icon button** directly inside **YouTube's action bar** next to Like / Share / Save (adapts to dark & light mode, works with SPA navigation).
  - Floats cleanly over `<video>` and `<audio>` players on other sites.
- **Unified Fluent Dark Desktop UI (`WindowChrome`):**
  - Custom frameless dark title bar with Windows 11 rounded corners, app icon badge, language switcher, and live service status.
  - Compact vector icon row actions (`▶` Start / Resume, `⏸` Pause, `↻` Retry, `✕` Cancel, `📁` Open Folder) with localized tooltips.
  - Custom dark confirmation dialogs (`ConfirmDialog`) across the entire app — no mismatched Win32 popups.
  - Live **quick search**, category filtering, **Clear Completed/Canceled**, and **minimize to System Tray** (`Open`, `Pause All`, `Resume All`, `Exit`).
  - Bottom **Speed Limit Pill** with 1-click presets (`Unlimited`, `500 KB/s`, `1 MB/s`, `2 MB/s`, `5 MB/s`, `10 MB/s`, `25 MB/s`, `Custom…` in `KB/s` or `MB/s`).
  - **13-action Right-Click Context Menu:** Open File, Open With…, Open Containing Folder (uses native `SHOpenFolderAndSelectItems`), Resume/Start, Pause, Redownload from Scratch, Copy URL, Copy File Path, Rename File, Move to Folder…, Properties & Connection Details (with **SHA-256** checksum & copy button), Remove from List, Delete File from Disk.
  - Direct file saving into the chosen folder (default: `%USERPROFILE%\Downloads`) with automatic duplicate renaming (`file (1).ext`) and NTFS `Zone.Identifier` (Mark-of-the-Web).
  - Optional clipboard watcher, scheduled downloads, and 30-second cancellable shutdown-on-completion.
- **12 Languages with Full RTL Support:** English (default), العربية (Arabic — automatic `RightToLeft` layout), Français, Español, Deutsch, Português, Русский, 中文, 日本語, 한국어, Türkçe, and हिन्दी.

---

## Architecture

```mermaid
flowchart LR
    Chrome["Chrome Extension (MV3)"] -- "Bearer Token (127.0.0.1:47831)" --> Bridge["DownloadManager.Bridge (ASP.NET Core Kestrel)"]
    Desktop["DownloadManager.Desktop (WPF .NET 10)"] -- "Auto-starts & Polls" --> Bridge
    Bridge --> Core["DownloadManager.Core (Engine & Queue)"]
    Core --> HTTP["HTTP/HTTPS Origin (8–32 Range Streams)"]
    Core --> Media["yt-dlp + FFmpeg (4K / Audio / Playlists)"]
    Core --> Disk["Downloads Folder + .parts/ + JSON State"]
```

---

## Project Structure

```text
.
├── DownloadManager.slnx                # .NET 10 solution
├── assets/                             # Brand logo & icon assets
│   ├── veloget-logo.svg                # Full vector app icon (squircle + mark)
│   ├── veloget-mark.svg                # Standalone transparent vector mark
│   ├── veloget-icon-512.png            # High-res 512×512 PNG icon
│   └── veloget-icon-256.png            # 256×256 PNG icon
├── src/
│   ├── DownloadManager.Core/           # Multi-stream HTTP engine, queue, scheduler, yt-dlp/FFmpeg wrappers
│   │   ├── DownloadEngine.cs           # Range probing, parallel part downloads, safe assembly & naming
│   │   ├── DownloadQueue.cs            # Persistence, concurrency (2 active jobs), pause/resume/cancel/batch
│   │   ├── DirectTransfer.cs           # Live byte/speed tracking and token-bucket throttling
│   │   ├── MediaEngine.cs              # Format inspection, playlist inspection, yt-dlp & FFmpeg execution
│   │   ├── MediaTools.cs               # Auto-discovery & SHA-256-verified tool installation
│   │   └── DownloadJob.cs              # Immutable job/progress models & typed exceptions
│   ├── DownloadManager.Bridge/         # Local Kestrel REST server (127.0.0.1:47831)
│   │   ├── Program.cs                  # Authenticated /v1/* HTTP API endpoints
│   │   └── MediaInspections.cs         # Background media inspection tracker
│   └── DownloadManager.Desktop/        # Fluent Dark WPF desktop client
│       ├── MainWindow.xaml(.cs)        # Custom WindowChrome, DataGrid, context menu, tray, search, speed pill
│       ├── DownloadDialog.xaml(.cs)    # Add URL, media format picker, folder & scheduling dialog
│       ├── BatchDialog.xaml(.cs)       # Batch URL & YouTube playlist fetcher
│       ├── ProgressWindow.xaml(.cs)    # Live per-connection bars, properties, SHA-256 calculator
│       ├── ConfirmDialog.xaml(.cs)     # Dark custom confirmation dialogs
│       ├── RenameDialog.xaml(.cs)      # In-place file rename dialog
│       ├── SpeedLimitDialog.xaml(.cs)  # Custom KB/s or MB/s speed limit dialog
│       ├── Localization.cs             # 12-language dictionary + RTL persistence
│       ├── BridgeClient.cs             # Local API HTTP client (45s timeout)
│       ├── BridgeStartup.cs            # Detects or spawns Bridge silently in background
│       └── Assets/app.ico              # Multi-resolution vector-generated icon
├── extension/                          # Google Chrome Manifest V3 extension
│   ├── manifest.json                   # Permissions & content script config (v0.2.3)
│   ├── icons/                          # Extension icons (16, 48, 128 PNG)
│   ├── background.js                   # Auto-capture handoff & message relay
│   ├── bridge.js                       # Authenticated local bridge client
│   ├── content.js                      # YouTube action-bar icon & floating player button
│   ├── i18n.js                         # 12-language extension translations
│   └── popup.{html,css,js}             # Pairing settings, language switcher & manual URL sender
└── tests/
    └── integration.py                  # End-to-end integration tests with local HTTP/media origin
```

---

## Prerequisites

- **Windows 10 or Windows 11 (x64)**
- **[.NET 10 SDK](https://dotnet.microsoft.com/download)** (to build from source)
- **Python 3.12+** (optional — only needed to run `tests/integration.py`)
- **Node.js 22+** (recommended for `yt-dlp` YouTube JS runtime support)
- **Google Chrome** or Chromium-based browser (for the extension)

> **Media tools (`yt-dlp`, `ffmpeg`, `ffprobe`):** On startup, the local bridge looks in `%LOCALAPPDATA%\DownloadManager\tools` and the app directory. If missing, it downloads official releases in the background and verifies their **SHA-256** checksums automatically. Set `DM_MEDIA_AUTO_INSTALL=0` to disable auto-installation and use your own binaries.

---

## Download (Ready-to-Use)

No developer tools or .NET installation required:

1. Go to the **[Latest Release](https://github.com/OTK-98/veloget/releases/latest)**.
2. Download:
   - **`veloget-windows-x64.zip`** — self-contained Windows 10/11 (x64) desktop app + background bridge.
   - **`veloget-extension.zip`** — Chrome / Edge / Brave extension package.
   - **`SHA256SUMS.txt`** — SHA-256 checksums to verify the archives.
3. Extract `veloget-windows-x64.zip` and double-click **`DownloadManager.Desktop.exe`**.

> **Windows SmartScreen note:** Because releases are currently unsigned, Windows may display *"Windows protected your PC"* on first launch. Click **More info → Run anyway**.

> **YouTube tip:** `yt-dlp`, `ffmpeg`, and `ffprobe` are downloaded automatically (SHA-256 verified). For best YouTube compatibility, install **[Node.js 22+](https://nodejs.org/)**.

---

## Getting Started (Build from Source)

### Run from source

```powershell
git clone https://github.com/OTK-98/veloget.git
cd veloget
dotnet run --project src/DownloadManager.Desktop
```

The desktop app automatically checks `http://127.0.0.1:47831` and launches the companion `DownloadManager.Bridge` silently in the background if it is not already running.

### Publish a standalone Release build

```powershell
dotnet publish src/DownloadManager.Desktop/DownloadManager.Desktop.csproj -c Release -r win-x64 --no-self-contained -o dist/DownloadManager
dotnet publish src/DownloadManager.Bridge/DownloadManager.Bridge.csproj -c Release -r win-x64 --no-self-contained -o dist/DownloadManager/Bridge
```

Launch `dist\DownloadManager\DownloadManager.Desktop.exe` directly — no terminal window is shown.

---

## Chrome Extension Setup

1. Click the **Extension Token** pill button in the bottom bar of VeloGet to copy your local security token to the clipboard.
   *(Or read it manually in PowerShell: `Get-Content (Join-Path $env:LOCALAPPDATA 'DownloadManager\bridge.token')`)*
2. Download and extract **`veloget-extension.zip`** from the [Latest Release](https://github.com/OTK-98/veloget/releases/latest) (or use the `extension/` folder if you cloned the repo).
3. Open `chrome://extensions`, enable **Developer mode**, click **Load unpacked**, and select the extracted extension folder.
4. Click the **VeloGet / Download Manager** extension icon:
   - Paste the 64-character bridge token.
   - Keep port `47831` and connections `16` (adjustable from `8` to `32`).
   - Choose your preferred language and optionally enable **Automatically capture Chrome downloads**.
   - Click **Save & Test Connection**.
5. Open any YouTube video — the circular download icon appears inside the action bar right next to **Like / Share / Save**.

---

## Environment Variables

| Variable | Default | Description |
| --- | --- | --- |
| `DM_PORT` | `47831` | Local loopback HTTP port for Bridge & Desktop |
| `DM_DATA_DIR` | `%LOCALAPPDATA%\DownloadManager` | Directory for `bridge.token`, `jobs/`, `settings.json`, `ui-settings.json` |
| `DM_DOWNLOAD_DIR` | `%USERPROFILE%\Downloads` | Default destination folder for downloaded files |
| `DM_TOOLS_DIR` | `%LOCALAPPDATA%\DownloadManager\tools` | Location of `yt-dlp.exe`, `ffmpeg.exe`, and `ffprobe.exe` |
| `DM_MEDIA_AUTO_INSTALL` | `1` | Set to `0` to disable automatic tool downloads |

---

## Local REST API

All endpoints listen exclusively on `http://127.0.0.1:<port>/v1` and require `Authorization: Bearer <bridge.token>`.

| Method & Path | Purpose |
| --- | --- |
| `GET /v1/health` | Health check (`{ "status": "ready" }`) |
| `GET /v1/downloads` | List all download jobs |
| `GET /v1/downloads/{id}` | Get job details and live per-part progress |
| `POST /v1/downloads` | Queue a direct HTTP(S) download |
| `POST /v1/downloads/{id}/pause` | Pause an active or scheduled job |
| `POST /v1/downloads/{id}/resume` | Resume a paused, failed, canceled, or `needs_url` job |
| `POST /v1/downloads/{id}/cancel` | Cancel a job (`{ "deleteParts": true\|false }`) |
| `POST /v1/downloads/{id}/redownload` | Restart a job from scratch |
| `POST /v1/downloads/{id}/remove` | Remove from list (`{ "deleteFile": true\|false }`) |
| `POST /v1/downloads/{id}/path` | Update stored path & filename after rename/move |
| `POST /v1/downloads/pause-all` | Pause all active/queued/scheduled jobs |
| `POST /v1/downloads/resume-all` | Resume all paused/failed jobs |
| `POST /v1/downloads/clear-finished` | Clear completed and canceled jobs |
| `POST /v1/settings/bandwidth` | Set global speed limit in `KiB/s` (`0` = unlimited) |
| `POST /v1/media/inspect` | Start async `yt-dlp` format inspection |
| `GET /v1/media/inspect/{id}` | Poll inspection status and available options |
| `POST /v1/media/downloads` | Queue a selected media format |
| `POST /v1/media/playlist` | Inspect a YouTube playlist URL (`--flat-playlist`) |
| `POST /v1/media/batch` | Queue multiple URLs or playlist entries at once |

---

## Testing

```powershell
dotnet build DownloadManager.slnx -c Release
python tests/integration.py
```

To also run the real HLS/DASH/MP4/MKV/MP3/M4A media test with `yt-dlp` and `ffmpeg`:

```powershell
$env:DM_TEST_TOOLS = Join-Path $env:LOCALAPPDATA 'DownloadManager\tools'
python tests/integration.py
```

Syntax-check the Chrome extension scripts:

```powershell
node --check extension/content.js
node --check extension/background.js
node --check extension/popup.js
node --check extension/bridge.js
node --check extension/i18n.js
```

---

## Localization

Translations live in two files:
- Desktop app: [`src/DownloadManager.Desktop/Localization.cs`](src/DownloadManager.Desktop/Localization.cs)
- Chrome extension: [`extension/i18n.js`](extension/i18n.js)

Supported languages: `en`, `ar` (RTL), `fr`, `es`, `de`, `pt`, `ru`, `zh`, `ja`, `ko`, `tr`, `hi`.

---

## Contributing

Contributions are warmly welcome! Please read [CONTRIBUTING.md](CONTRIBUTING.md) and our [Code of Conduct](CODE_OF_CONDUCT.md) before opening a pull request.

- Found a bug? [Open a bug report](https://github.com/OTK-98/veloget/issues/new?template=bug_report.md).
- Have an idea? [Request a feature](https://github.com/OTK-98/veloget/issues/new?template=feature_request.md).
- Found a security issue? See [SECURITY.md](SECURITY.md).

---

## License

VeloGet is open-source software licensed under the [MIT License](LICENSE).
