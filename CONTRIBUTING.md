# Contributing to VeloGet

Thank you for your interest in contributing to **VeloGet**! Bug reports, translations, documentation improvements, and feature pull requests are all welcome.

## Development Setup

1. Fork and clone the repository:
   ```powershell
   git clone https://github.com/<your-username>/veloget.git
   cd veloget
   ```
2. Install prerequisites:
   - [.NET 10 SDK](https://dotnet.microsoft.com/download) (Windows 10/11)
   - Python 3.12+ (for `tests/integration.py`)
   - Node.js 22+ (for extension checks and `yt-dlp` JS runtime)
3. Build and run the desktop client:
   ```powershell
   dotnet build DownloadManager.slnx -c Release
   dotnet run --project src/DownloadManager.Desktop
   ```

## Running Checks Before Submitting a PR

```powershell
# 1. Build with zero warnings/errors
dotnet build DownloadManager.slnx -c Release

# 2. Run end-to-end integration tests
python tests/integration.py

# 3. Validate Chrome extension syntax
node --check extension/content.js
node --check extension/background.js
node --check extension/popup.js
node --check extension/bridge.js
node --check extension/i18n.js
```

## Coding Guidelines

- **Keep changes focused:** One logical fix or feature per pull request.
- **Match the existing dark design system:** Reuse styles from `src/DownloadManager.Desktop/App.xaml`, `WindowStyleHelper.AttachRoundedCorners(this)`, and `ConfirmDialog` rather than introducing native `MessageBox.Show` popups or unstyled windows.
- **Preserve RTL/LTR safety:** URLs, file paths, speeds, sizes, and progress bars should remain `FlowDirection="LeftToRight"`.
- **No personal paths or secrets:** Never commit `bridge.token`, `dist/`, `bin/`, `obj/`, or local machine paths.

## Adding or Updating Translations

VeloGet supports 12 languages across both the desktop app and Chrome extension:

- Desktop translations: `src/DownloadManager.Desktop/Localization.cs`
- Extension translations: `extension/i18n.js`

When adding a new UI string key, please add English (`en`) as the fallback and include translations for the other supported languages (or note which languages need review in your PR).

## Pull Request Process

1. Create a feature branch from `main` (e.g., `git checkout -b feat/your-feature`).
2. Make your changes and ensure all checks above pass.
3. Open a Pull Request describing the motivation, changes made, and how you tested them.
4. For UI changes, please attach screenshots (both LTR and RTL if layout changed).
