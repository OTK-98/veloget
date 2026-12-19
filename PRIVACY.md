# VeloGet Browser Extension Privacy Policy

**Last updated:** December 19, 2026

The **VeloGet** browser extension is a local companion for the VeloGet Windows desktop application. It is designed to operate entirely on your device.

## What Data Is Handled
- **Configuration stored locally (`chrome.storage.local`):** your bridge token, local server port, parallel connection count, auto-capture settings, minimum capture size, excluded domain list, preferred media quality, media prefetch toggle, and selected UI language.
- **Download & media URLs you send or capture:** sent strictly to the local loopback server (`http://127.0.0.1:<port>`) hosted by VeloGet on your own PC so the desktop app can download the file or inspect available formats.

## What Is NOT Collected
- No browsing history is collected, logged, or uploaded.
- No analytics, telemetry, ads, or third-party tracking scripts are used.
- No tokens, URLs, or personal data are ever transmitted to any remote server controlled by the VeloGet developers or third parties.

## Network Communication & Native Messaging
The extension's host permission is restricted exclusively to `http://127.0.0.1/*` (localhost loopback). It also uses the browser's `nativeMessaging` permission solely to communicate locally with the companion VeloGet bridge (`com.veloget.bridge` / `DownloadManager.Bridge.exe`) installed on your own Windows PC so the extension can pair automatically and start the local bridge when needed. All communication stays strictly on your device, protected by a random 64-character bearer token generated locally on your machine.

## Data Control
You can inspect, change, or clear all stored extension settings at any time from the extension popup or by removing the extension in your browser settings.

## Contact
For questions or security reports, please open an issue at https://github.com/OTK-98/veloget/issues or review [SECURITY.md](SECURITY.md).
