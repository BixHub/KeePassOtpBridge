# Bix KeePassOTP 2.1.2

- Let KeePass include this plugin in its native update check after explicit opt-in under Settings. Off by default. When enabled, KeePass can request public version metadata from GitHub, including during automatic checks. No automatic installation.
- Added offline tests of the KeePass 2.61 plugin loader, version comparison and update dialog with synthetic responses.

# Bix KeePassOTP 2.1.1

- Renamed KeePassOtpBridge to Bix KeePassOTP in the plugin list, menus and dialogs. The DLL name, install folder, preferences and backup locations stay the same.
- Refreshed the English and German walkthroughs with synthetic examples. The last published version under the previous name is 2.1.0.

# KeePassOtpBridge 2.1.0

- One bilingual workflow for camera, selected screen region, file drop, file picker and masked manual entry. Added bounded plaintext Aegis and 2FAS import.
- Compare a source again after reopening, inspect duplicate keys and conflicting settings, find entries or convert supported legacy fields after explicit review.
- Added 7-digit TOTP, custom periods and optional Smart Copy. Kept native fields, verified pre-change snapshots and manual saving.
- Automated checks use synthetic data. Physical cameras, mixed monitor scaling and mobile clients need separate validation.

# KeePassOtpBridge 2.0.1

- Accept ready Windows fixed and removable drives for KDBX imports without checking the provider, volume label or file system. Network drives and UNC paths remain unsupported.
- Show the local backup location for removable media before confirmation. Abort if the drive type changes. Keep raw QR image imports on fixed drives only.

# KeePassOtpBridge 2.0.0

First standalone release. No previous plugin version is required.

- Review Google Authenticator transfer batches and individual setup QR codes from a webcam or local images. Match existing entries, search by folder and login, or explicitly create a new entry.
- Keep native KeePass TOTP fields and entry history, verify an encrypted pre-import backup and leave saving to the user.
- Show a live 2FA column, copy a fresh code or reveal a single setup QR after confirmation.
- New since the personal 1.x builds: German and English UI, full dependency package, pinned compiler, synthetic tests and Windows CI.

Target: KeePass 2.61 on Windows with .NET Framework 4.8. No Android plugin, browser extension, mobile export, HOTP or custom periods. Binaries are unsigned. See SECURITY.md before use.
