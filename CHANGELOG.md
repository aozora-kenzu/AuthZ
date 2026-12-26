# Changelog

All notable changes to **AuthZ** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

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
