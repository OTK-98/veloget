# Security Policy

## Security Model

VeloGet is designed around strict local-only defaults:

- **Loopback binding:** `DownloadManager.Bridge` listens exclusively on `127.0.0.1` and rejects non-loopback `Host` headers.
- **Bearer token authentication:** Every `/v1/*` request requires a 256-bit cryptographically random token stored at `%LOCALAPPDATA%\DownloadManager\bridge.token`, compared in constant time (`CryptographicOperations.FixedTimeEquals`).
- **Browser origin restriction:** Cross-origin browser requests are rejected unless they originate from a `chrome-extension://` origin.
- **No cookie/credential forwarding:** The HTTP client and `yt-dlp` invocations run with cookies disabled (`UseCookies = false`, `--no-cookies`). Embedded credentials in URLs are rejected.
- **Path & filename sanitization:** Suggested filenames are stripped of path separators, control characters, and reserved Windows device names (`CON`, `PRN`, `AUX`, `NUL`, `COM*`, `LPT*`).
- **Mark-of-the-Web:** Completed files written to NTFS drives receive the standard `Zone.Identifier` (`ZoneId=3`) stream.
- **Verified media tools:** Automatically downloaded `yt-dlp` and `FFmpeg` binaries are verified against their published **SHA-256** checksums before installation.

## Reporting a Vulnerability

If you discover a security vulnerability in VeloGet, **please do not open a public GitHub issue**.

Instead, please report it privately using one of the following:
1. GitHub **Private Vulnerability Reporting** (Security tab → *Report a vulnerability*), if enabled on this repository.
2. Email the maintainer at `bakhti.khaled@hotmail.com` with `[VeloGet Security]` in the subject line.

Include steps to reproduce, the affected component (`Core`, `Bridge`, `Desktop`, or `extension`), and any suggested fix. You can expect an initial response as soon as possible.
