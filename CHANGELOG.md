# Changelog

All notable changes to **AuthZ** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.0.1] - 2027-01-02
Security hardening, stability fixes, and UI/UX refinements across AuthZ.

### Security
- Clear sensitive secrets, QR payloads, passphrases, and preview bitmaps from memory when locking the vault (`LockVault`).
- Enforce automatic clipboard clear countdown when copying permanent `otpauth://` / `otpauth-migration://` URIs from the QR export modal.
- Harden `PortableUpdaterService` to require valid `.sha256` verification (fail-closed), sanitize staged version paths, clean up staged binaries on verification failure, and refuse overwriting `dotnet.exe`.
- Enhance `SecretRedactor` to redact registered Base32 secrets even when formatted with spaces or dashes.

### Added
- Full 7-digit OTP support in the Account Editor and code masking/formatting alongside 6-digit and 8-digit accounts.
- Paginated multi-batch Google Authenticator migration QR export (`batch_size` / `batch_index`) for vaults with more than 10 accounts.
- Functional Compact Card Layout toggle with responsive card sizing and active state styling.
- Quick clear button (`×`) in the vault search box, auto-scroll in the Live Logs drawer, and automatic embedding/restoration of custom local account icons inside `.authz` portable backups.

### Changed
- Move vault encryption/persistence (PBKDF2-SHA256) and QR decoding from image files/clipboard off the UI thread to prevent freezes during copying, editing, or scanning high-resolution screenshots.
- Use a dedicated long-timeout `HttpClient` for portable updater binary downloads so large releases do not time out on slower connections.
- Update project website links to `https://akzhub.dev`.

### Fixed
- Prevent `MainWindow` from becoming permanently hidden if `ScreenQrSnipWindow` is closed externally (e.g., `Alt+F4`) and ensure second-instance activation restores hidden windows.
- Keep the custom window titlebar (drag, minimize, maximize, close) interactive while the Lock Screen or modal overlays are displayed, and auto-focus the unlock passphrase box.
- Block global keyboard shortcuts (`Ctrl+N`, `Ctrl+F`, `Ctrl+P`, `Ctrl+L`) while modals are open, and switch inactivity auto-lock activity tracking to tunnelled pointer/key events so active typing/clicking never triggers false auto-lock.
- Synchronize UI controls and states: live editor favicon preview when `Issuer`/`WebsiteDomain` changes, Reveal/Hide and Maximize/Restore icons, Accent picker selection indicator, `AutoLock`/`LockOnMinimize` enabled states, updater button disabled states, `Recently Used` resort after copy, and group filter fallback after delete/restore.
- Fix `.ico` custom icon and favicon rendering by converting/normalizing to PNG with fallback decoding, fix `BI_BITFIELDS` 32-bit DIB clipboard offset calculation, fix `FaviconService` in-flight task race conditions, preserve normal window bounds when closing while maximized, prevent `Math.Abs(int.MinValue)` overflow in accent picking, clean up orphaned `.tmp` files on atomic write errors, fix SemVer pre-release numeric comparison, and normalize Base32 secrets during duplicate import detection.
- Polish UI/UX details: ignore titlebar button double-clicks for maximize toggle, fix Master Passphrase form column alignment, guard `ShowToast()` dispatcher calls and cache brushes, and eliminate double persistence when toggling `ForceSmoothAnimations`/`ReducedMotion`.

## [1.0.0] - 2026-12-26
Initial portable release of AuthZ 2FA/OTP desktop authenticator for Windows.

### Added
- RFC 6238 TOTP and RFC 4226 HOTP code generation supporting SHA-1, SHA-256, SHA-512, 6/8 digits, custom periods, live smooth countdown ring, and next-code preview.
- Local QR code scanner supporting full desktop screen capture (Win32 `BitBlt` + `CAPTUREBLT`), interactive drag-to-snip screen overlay fallback, Windows clipboard image/URI paste, and image file import (PNG/JPG/BMP/WebP/GIF).
- Standard `otpauth://` URI import/export, individual account QR export (PNG & URI), and Google Authenticator migration (`otpauth-migration://offline?data=...`) protobuf decoder and exporter.
- Optional Google Favicon service icon grabber with portable offline cache (`data/icons/`), per-account Website/Domain override, custom local icon picker (`data/icons/custom/`), privacy toggle, and cache management in Settings.
- Encrypted local vault (`data/vault.dat`) protected with Windows DPAPI (`CurrentUser`) by default, plus optional AES-256-GCM + PBKDF2-SHA256 Master Passphrase Lock with idle auto-lock and lock-on-minimize.
- Cross-PC encrypted portable backup and restore (`.authz`) with merge or replace modes.
- Privacy Mode (mask OTP codes until clicked/revealed), Auto-Clear Clipboard countdown, and automatic secret redaction in live UI logs and daily file logs.
- Zed.dev-inspired frameless GitHub Dark interface built with .NET 10, Avalonia UI 12, CommunityToolkit.Mvvm, embedded `IoskeleyMono` font, and Hugeicons SVGs.
- Single-instance named Mutex + Named Pipe activation guard, multi-monitor validated `data/window-state.json`, `ForceSmoothAnimations` override, and GitHub Releases portable updater with SHA-256 verification.
