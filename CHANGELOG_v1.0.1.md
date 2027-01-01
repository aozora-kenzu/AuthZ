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
