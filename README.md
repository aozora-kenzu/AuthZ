<p align="center">
  <img src="src/AuthZ.App/Assets/appicon.png" width="96" alt="AuthZ Icon" />
</p>

<h1 align="center">AuthZ v1 (v1.0.1)</h1>

<p align="center">
  Portable Windows desktop 2FA/OTP authenticator (TOTP/HOTP, QR scanner, Google Authenticator migration, DPAPI &amp; AES-256-GCM vault) built with .NET 10, Avalonia UI 12, and CommunityToolkit.Mvvm.
</p>

<p align="center">
  <a href="https://github.com/aozora-kenzu/AuthZ/actions/workflows/ci.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/AuthZ/ci.yml?logo=githubactions&amp;logoColor=white" alt="CI" /></a>
  <a href="https://github.com/aozora-kenzu/AuthZ/actions/workflows/release.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/AuthZ/release.yml?logo=githubactions&amp;label=release&amp;logoColor=white" alt="Release build" /></a>
  <a href="https://github.com/aozora-kenzu/AuthZ/releases"><img src="https://badges.botsec.dev/github/v/release/aozora-kenzu/AuthZ?logo=github&amp;logoColor=white" alt="Release" /></a>
  <a href="https://github.com/aozora-kenzu/AuthZ/commits/main"><img src="https://badges.botsec.dev/github/last-commit/aozora-kenzu/AuthZ?logo=github&amp;logoColor=white" alt="Last commit" /></a>
</p>
<p align="center">
  <a href="LICENSE"><img src="https://badges.botsec.dev/github/license/aozora-kenzu/AuthZ?logo=github&amp;logoColor=white" alt="License" /></a>
  <a href="https://github.com/aozora-kenzu/AuthZ/releases"><img src="https://badges.botsec.dev/github/downloads/aozora-kenzu/AuthZ/total?logo=github&amp;logoColor=white" alt="Total downloads" /></a>
  <img src="https://badges.botsec.dev/badge/Windows-10%2F11-0078D4" alt="Windows 10/11" />
  <img src="https://badges.botsec.dev/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10" />
  <img src="https://badges.botsec.dev/badge/Avalonia-12.2-3fb950?logo=avaloniaui&amp;logoColor=white" alt="Avalonia 12.2" />
</p>
<p align="center">
  <a href="https://t.me/AozoraKZ"><img src="https://badges.botsec.dev/badge/Telegram-2CA5E0?logo=telegram&amp;logoColor=white" alt="Telegram" /></a>
  <a href="mailto:aozora@botsec.dev"><img src="https://badges.botsec.dev/badge/Email-D14836?logo=gmail&amp;logoColor=white" alt="Email" /></a>
  <a href="https://akzhub.dev"><img src="https://badges.botsec.dev/badge/Website-58a6ff?logo=googlechrome&amp;logoColor=white" alt="Website" /></a>
  <a href="https://sociabuzz.com/akz_team/tribe"><img src="https://badges.botsec.dev/badge/Donate-SociaBuzz-7ACA41?logo=githubsponsors&amp;logoColor=white" alt="Donate on SociaBuzz" /></a>
</p>

<p align="center">
  <img src="docs/screenshots/hero-vault.png" width="100%" alt="AuthZ Active Vault Workspace" />
</p>

## Overview

**AuthZ** is a 100% portable single-file Windows desktop 2FA/OTP authenticator designed for developers, engineers, and security-conscious users. Built with a Zed.dev-inspired frameless **GitHub Dark** interface, embedded **Ioskeley Mono** typography, and **Hugeicons** vector icons, AuthZ stores all encrypted secrets, preferences, window state, backups, and redacted logs strictly inside a local `data/` folder beside `AuthZ.exe`—with zero Windows Registry writes, zero `%AppData%` pollution, and zero administrator elevation (`asInvoker`).

> [!IMPORTANT]
> **Independent Application Disclaimer:** **AuthZ** is an independent, open-source desktop application developed by Aozora Kenzu / AKZ Team. While it supports importing and exporting standard `otpauth-migration://` payloads compatible with Google Authenticator, AuthZ is **not affiliated with, endorsed, sponsored, or officially supported by** Google, Google Authenticator, or any other authentication service provider. All trademarks belong to their respective owners.

## Screenshots

| Vault & Live OTP Codes | Import, QR Scanner & Backup |
| :---: | :---: |
| ![Vault & Live OTP Codes](docs/screenshots/vault-active.png) | ![Import, QR Scanner & Backup](docs/screenshots/import-backup.png) |
| **Security & Settings** | **About & Portable Updater** |
| ![Security & Settings](docs/screenshots/settings-security.png) | ![About & Portable Updater](docs/screenshots/about-updater.png) |

## Highlights

- **RFC-Compliant TOTP & HOTP Engine:** Full support for **TOTP (RFC 6238)** and **HOTP (RFC 4226)** using `SHA-1`, `SHA-256`, or `SHA-512`, `6`, `7`, or `8` digits, custom periods (`5–300s`), smooth real-time countdown rings with semantic warning colors, optional next-code preview, and one-click HOTP counter stepping.
- **Offline Local QR Scanner (Screen, Snip Overlay, Clipboard & Image):** Capture QR codes directly from any monitor on your desktop (with automatic interactive drag-to-snip overlay fallback), paste QR screenshots or `otpauth://` URIs from the Windows clipboard, or open PNG/JPG/BMP/WebP/GIF files—100% locally with zero external network calls.
- **Google Authenticator Migration & QR Export:** Built-in zero-dependency protobuf decoder and paginated multi-batch encoder for `otpauth-migration://offline?data=...`, plus per-account `otpauth://` QR generation and PNG export so you can move seamlessly between desktop and mobile devices.
- **Service Favicons & Custom Account Icons:** Optional background Google Favicon grabber with portable offline cache (`data/icons/`), per-account custom Website/Domain override, custom local image icons (`data/icons/custom/`, automatically embedded in `.authz` backups), privacy toggle in Settings, and automatic fallback to color-coded initial badges.
- **Layered Encryption & Cross-PC Backups:** Protects `data/vault.dat` using **Windows DPAPI (`CurrentUser`)** out of the box, with optional **Master Passphrase Lock** (**AES-256-GCM + PBKDF2-SHA256**, 310,000 iterations), idle auto-lock, lock-on-minimize, and portable **`.authz`** encrypted backup/restore (merge or replace).
- **Privacy-First Desktop Experience:** Includes **Privacy Mode** (mask all codes until revealed or copied), **Auto-Clear Clipboard** with live countdown indicator, automatic secret redaction (`SecretRedactor`) across UI/file/crash logs, single-instance named Mutex guard, multi-monitor `window-state.json` persistence, `ForceSmoothAnimations` override, and GitHub Releases self-updater with `.sha256` verification.

## Supported Capabilities

- **OTP Standards:** TOTP (RFC 6238), HOTP (RFC 4226), `SHA1` / `SHA256` / `SHA512`, 6, 7, or 8 digits, custom periods, RFC 4648 Base32 normalization & validation.
- **Account Organization:** Collections / Groups (`General`, `Work`, `Personal`, `Finance`, `DevOps`, or custom), Pinning, Compact Card Layout toggle, instant search (`Ctrl+F`), sort modes (`Pinned & Issuer`, `Issuer A-Z`, `Recently Used`, `Recently Added`), optional service favicons & custom local account icons, color-coded accent badges, and notes.
- **Import & Export:** Manual add/edit with live OTP preview & random secret generator, `otpauth://totp/...` & `otpauth://hotp/...` URI import/export, Google Authenticator `otpauth-migration://` multi-account import/export, Screen/Clipboard/Image QR scanning, and `.authz` AES-256-GCM portable backups.
- **Keyboard Shortcuts:** `Ctrl+F` (focus search), `Ctrl+N` (add account), `Ctrl+P` (toggle Privacy Mode), `Ctrl+L` (lock vault), `Esc` (close active modal).
- **Portable Updater:** Checks GitHub Releases API (manual & optional startup check), downloads `AuthZ.exe`, verifies `AuthZ.exe.sha256`, atomically replaces the executable with `.bak` rollback without touching `data/`, and relaunches cleanly.

## Portable Setup & Directory Layout

Download `AuthZ.exe` (or extract `AuthZ-v1.0.1-win-x64-portable.zip`) into any writable folder and run it directly:

```text
AuthZ/
|-- AuthZ.exe
`-- data/
    |-- vault.dat            (DPAPI or AES-256-GCM Master-Passphrase encrypted OTP vault)
    |-- settings.json        (privacy, clipboard auto-clear, motion, and update preferences)
    |-- window-state.json    (multi-monitor validated window position, size, and state)
    |-- logs/
    |   `-- authz-YYYYMMDD.log (secret-redacted daily runtime logs)
    |-- icons/               (cached service favicons & custom/ local account icons)
    |-- backups/             (optional user-exported .authz encrypted backups)
    `-- updates/             (temporary staging folder for verified portable updates)
```

## Build, Test & Publish from Source

Requirements: **Windows 10/11 (x64)** and **.NET 10 SDK**.

```powershell
# Run unit tests and publish single-file portable win-x64 executable + SHA-256
.\build.bat --no-pause
```

Or run the commands manually:

```powershell
dotnet restore AuthZ.slnx
dotnet test AuthZ.slnx -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/publish.ps1
```

Published output is placed in `dist/win-x64/`:
- `dist/win-x64/AuthZ.exe`
- `dist/win-x64/AuthZ.exe.sha256`

## Solution Architecture

```text
AuthZ/
|-- AuthZ.slnx
|-- build.bat
|-- scripts/
|   |-- publish.ps1          (test, single-file win-x64 publish, SHA-256 checksum)
|   `-- generate-icon.ps1    (programmatic GitHub Dark shield-key .png & multi-size .ico)
|-- src/
|   |-- AuthZ.Core/          (OTP engine, URI/Google migration, DPAPI, AES-256-GCM, QR, favicons, updater, mutex)
|   `-- AuthZ.App/           (Avalonia UI 12 desktop shell, ViewModels, GitHub Dark theme, embedded assets)
|-- tests/
|   `-- AuthZ.Core.Tests/    (xUnit RFC 4226/6238 vectors, migration, crypto, QR, SemVer tests)
`-- .github/workflows/
    |-- ci.yml               (Windows .NET 10 build & test on push/PR)
    `-- release.yml          (tag v*.*.* validation, publish, ZIP, 4-asset GitHub Release)
```

## Support & Links

- **Developer:** Aozora Kenzu
- **Organization:** AKZ Team
- **Email:** [aozora@botsec.dev](mailto:aozora@botsec.dev)
- **Website:** [https://akzhub.dev](https://akzhub.dev)
- **Telegram:** [@AozoraKZ](https://t.me/AozoraKZ)
- **Repository:** [https://github.com/aozora-kenzu/AuthZ](https://github.com/aozora-kenzu/AuthZ)
- **Donate:** [https://sociabuzz.com/akz_team/tribe](https://sociabuzz.com/akz_team/tribe)

## License

Released under the [MIT License](LICENSE) — Copyright © 2026 Aozora Kenzu / AKZ Team.
