# AGENTS.md — Spesifikasi Project AuthZ

Dokumen ini melengkapi aturan global desktop (`../AGENTS.md`) khusus untuk **AuthZ** (`aozora-kenzu/AuthZ`).

## Ringkasan Domain
- **Nama App / Repo:** `AuthZ` (`https://github.com/aozora-kenzu/AuthZ`)
- **Fungsi Utama:** Aplikasi Authenticator 2FA/OTP portabel untuk Windows (`AuthZ.exe`) yang mendukung TOTP (RFC 6238), HOTP (RFC 4226), pemindaian QR Code lokal (layar, clipboard, file gambar), impor/ekspor Google Authenticator (`otpauth-migration://`), dan backup terenkripsi portabel (`.authz`).
- **Akses / Hak:** `asInvoker` (tanpa UAC/Admin).

## Arsitektur Spesifik
- `src/AuthZ.Core`:
  - `Otp/`: `Base32Codec`, `OtpEngine` (SHA1/SHA256/SHA512, 6/8 digit), `OtpAuthUriParser`, `GoogleMigrationParser` (protobuf decoder/encoder lokal).
  - `Security/`: `DpapiProtector` (Windows DPAPI `CurrentUser`), `VaultCryptoService` (AES-256-GCM + PBKDF2-SHA256), `SecretRedactor`.
  - `Qr/`: `QrCodeService` (`QRCoder` + `ZXing.Net` + capture layar Win32).
  - `Icons/`: `FaviconService` (Google Favicon Grabber opsional + cache `data/icons/` + ikon kustom lokal `data/icons/custom/`).
  - `Storage/`: `PortablePaths`, `VaultStore` (`data/vault.dat`, `data/settings.json`, `data/window-state.json`, `data/icons/`, `data/logs/`).
  - `SystemServices/`: `SingleInstanceGuard` (named Mutex + Named Pipe aktivasi), `PortableUpdaterService` (GitHub Releases + `.sha256` + swap `.exe` tanpa menyentuh `data/`).
- `src/AuthZ.App`:
  - UI Avalonia 12 bergaya Zed.dev + palet ketat GitHub Dark + font tunggal `IoskeleyMono` + ikon vektor `Hugeicons` tertanam (`AvaloniaResource`).
  - `Services/AppAnimationPolicy.cs` mengelola `ForceSmoothAnimations` (default `true`, saling eksklusif dengan `ReducedMotion`).
- `tests/AuthZ.Core.Tests`: xUnit untuk vektor RFC 4226/6238, URI/migrasi Google Authenticator, DPAPI/AES-256-GCM, redaksi secret, QR round-trip, dan SemVer updater.

## Override & Catatan Keamanan
- Jangan pernah mencatat secret Base32, query `secret=`, atau payload `otpauth-migration://` tanpa melewati `SecretRedactor`.
- Pastikan `data/vault.dat` selalu ditulis secara atomic (`.tmp` -> `File.Move(..., overwrite: true)`).
