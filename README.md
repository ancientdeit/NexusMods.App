# Nexus Mods App Custom

This is the unofficial `ancientdeit` fork of the Nexus Mods App. It adds safer Cyberpunk 2077 synchronization and builds self-contained Windows x64 packages on GitHub Actions. The upstream Nexus Mods team and contributors retain credit for the original app. [Upstream source](https://github.com/Nexus-Mods/NexusMods.App) · [GPL-3.0 license](LICENSE.md)

## Install on Windows x64

1. Download the portable ZIP or Inno Setup installer and `SHA256SUMS.txt` from the [fork's GitHub Releases](https://github.com/ancientdeit/NexusMods.App/releases). For an untagged build, download the `NexusModsApp-Custom-win-x64` artifact from a successful [Windows x64 build](https://github.com/ancientdeit/NexusMods.App/actions/workflows/build-windows.yml).
2. Compare the package's SHA-256 hash with the entry in `SHA256SUMS.txt`. The packages are unsigned.

   ```powershell
   Get-FileHash .\NexusModsApp-Custom-win-x64.zip -Algorithm SHA256
   Get-FileHash .\NexusModsApp-Custom-win-x64-Setup.exe -Algorithm SHA256
   ```

3. Extract the entire ZIP into its own folder and run `NexusMods.App.exe`, or run the setup executable. **About** shows the custom version. Future builds are available through this fork's release page.

### Migrate from the official app

Close both apps. Copy `%LOCALAPPDATA%\NexusMods.App` and any folders configured separately for the data model or archives. Preserve independent copies of your game saves, configuration and manual mods. Install or extract the fork into its own application directory and open it under the same Windows account.

The fork uses the existing database schema, archive format and app data location. Existing loadouts, installed mods, downloads, collections and settings are available through the same data. Run one app at a time because they share that data. Use the fork's installer uninstall entry or remove the portable application directory to remove the binaries. The separate `uninstall-app` CLI command is intended for deleting application data as part of a full uninstall.

## Cyberpunk 2077 backups

The upstream synchronizer could select about 83 GB of files for backup and reject the operation at a fixed 5 GB limit. It combined disk, loadout and archive state and could put stock archives without current hash records on the same backup path as externally added files. A dry run identifies the actual files selected on a given installation.

Choose **Settings → Advanced → Synchronization backup policy**.

| Policy | Behavior |
| --- | --- |
| Game default | Smart for Cyberpunk 2077, Full for other games. Preserves an existing Cyberpunk full-backup preference. |
| Full Backup | Backs up files selected for protection and checks available space before writing. |
| Smart Backup | Matches the file path, size and full-file hash against verified game content. Keeps verified originals in place when safe. Unverified or modified content remains eligible for backup, including manual mods and configuration. |
| Disabled Backup | Requires acknowledgment when saved. Synchronization creates no new backup copies. An operation that would overwrite or delete unprotected files needs authorization from the current dry-run plan. |

Set a maximum uncompressed backup size in GiB with the CLI. The default `0` uses available disk space. Open **Preview changes → Dry run** to review file classifications, hashes, planned actions, backup reasons and disk estimates without changing game files. The [troubleshooting guide](TROUBLESHOOTING.md) covers the CLI, baseline refresh, and recovery.

## Development

- [Build and release instructions](BUILD.md)
- [Investigation and implementation plan](IMPLEMENTATION_PLAN.md)
- [Patch notes](PATCH_NOTES.md)
- [Upstream user and contributor documentation](https://nexus-mods.github.io/NexusMods.App/)
