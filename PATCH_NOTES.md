# Patch notes

## 0.21.1-custom.1

- Replaced the fixed 5 GB synchronization guard with a configurable upper limit and a backup-volume free-space check.
- Added Full, Smart and Disabled backup policies. Cyberpunk 2077 defaults to Smart while preserving an existing full-backup preference.
- Removed Cyberpunk's blanket archive-directory exclusion. Smart verifies individual files and preserves verified stock archives across Steam and GOG game updates. Unknown files, user configuration and manually installed mods retain backup protection.
- Added manual Steam and GOG baseline refresh for verified base-game and Phantom Liberty archives. Baseline records live outside the application database and are tied to the detected installation and store version.
- Added per-file diagnostics and a desktop and command-line dry run. Disabled Backup requires acknowledgment and a matching plan token before an unprotected overwrite or deletion.
- Preserved the database and archive formats and added fail-closed checks before modifying game files. The full-uninstall command now retains recovery copies when a game reversion fails.
- Branded the build as an unofficial fork, added the custom version to **About**, and removed the automatic upstream app release check.
- Added native Windows x64 GitHub Actions packaging for an unsigned self-contained ZIP and Inno Setup installer, with SHA-256 hashes and tagged releases.
