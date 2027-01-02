# Security and privacy

This unsigned plugin runs with the privileges of KeePass. Only install a build you trust. Checksums check bytes, not authorship. The build downloads pinned dependencies; the plugin itself has no network client or telemetry. KeePass, the OS, other plugins, cloud clients and camera drivers remain outside its control.

## Optional plugin version check (2.1.2+)

By default the plugin provides no update URL. Explicit consent under **Settings → Plugin update checks (GitHub)** sets `OtpBridge.AllowGitHubUpdateChecks` in KeePass custom configuration. Anyone sharing or copying that configuration can inherit this preference. The plugin supplies only `https://raw.githubusercontent.com/BixHub/Bix-KeePassOTP/main/version.txt`. KeePass, not the plugin, may fetch it during manual or automatic checks. This discloses interest in this plugin, source IP, timing and normal request metadata to the host and potentially network intermediaries. No account, OTP, database identifier or local plugin version is appended. **Off** applies to future checks; it does not cancel requests already collected by KeePass, erase logs or disable checks for KeePass or other plugins.

The HTTPS file is unsigned. A stale cache or compromised publisher could suppress or misreport an update. Treat the result as advisory, not proof of authenticity or an installation instruction. The plugin never downloads or installs a replacement.

## What the importer changes

* QR contents are credentials. Keep them out of chats, public tickets, logs, synced folders and screenshots. Camera frames are processed in memory. Image files you selected still exist after import. File pickers, thumbnails, memory dumps and OS caches may retain information; managed memory cannot guarantee immediate erasure.
* Screen capture reads only the region you select once, after the overlay closes. Watch for moving windows and disable screen sharing. Plaintext backups can expose every factor at once. Only use trusted files on local, non-synced storage; the plugin does not erase originals or decrypt exports.
* A title/host and login match is a suggestion, not proof of account ownership. Check issuer, login and destination. Matching compares recognized keys in eligible entries, not other databases, opaque plugin data, history, templates or trash. Duplicate targets in one selection are refused. A successful comparison cannot verify login with a provider.
* Ordinary import blocks existing OTP configurations. Conversion deliberately replaces only recognized legacy fields on explicitly selected entries with native fields, retaining the old record in KeePass history subject to its retention policy. The old plugin may no longer recognize the entry. Keep separate recovery access.
* Smart Copy is off by default. Keep the same entry and window active while waiting for rollover. A cancelled copy does not clear a prior clipboard value.
* Review precedes a byte-for-byte encrypted snapshot of the **saved** KDBX. The file hash must match KeePass before any entry is changed. No automatic save. Keep an independent recovery copy.
* Windows drive classification determines the backup destination, not the connector, vendor, volume label or file system. Fixed drives (including some USB disks) store the backup beside the KDBX. For removable drives the encrypted copy remains on this computer under `%LOCALAPPDATA%\OtpBridge\Backups` even after ejection. If this fixed-drive location is unavailable, the import stops; it does not fall back to the removable medium. Cancel on a shared PC if this is not acceptable.
* A ready drive does not prove device identity, write access or remote sync. Even fixed drives can contain synced folders. Avoid concurrent editors, wait for sync before import and after saving, and keep the drive connected until saving finishes. Network drives, UNC paths and reparse points are not supported. The removable-drive rule applies to encrypted databases, **not** to unencrypted QR files.
* To undo before saving, close without saving only if there are no other wanted edits. After saving, preserve the current file, open a separate copy of the pre-import backup with the original credentials and reconcile changes before replacing anything. Never blindly overwrite a synchronized vault. Manage retention of encrypted backups yourself.
* The optional 2FA column can reveal short-lived codes on screen. Copy uses KeePass clipboard handling for current digits, not setup keys; clipboard managers or sync may retain them. The separately confirmed setup QR contains the long-term secret. Scanning creates another copy, not an independently revocable factor. Rotate the enrollment at the provider if it was exposed.
* Keeping both factors in one vault changes your threat model. Retain independent recovery codes or a separate hardware factor where appropriate. Keep the original authenticator until you have verified each account.

## Reporting

Use a private channel to the repository owner, or GitHub private vulnerability reporting if enabled. Use synthetic data only. Do not send database files, QR codes, setup URIs, live codes or credential-bearing screenshots, even privately. Include KeePass, Windows and plugin versions and minimal reproduction steps.
