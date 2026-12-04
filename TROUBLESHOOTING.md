# Troubleshooting and recovery

## Synchronization wants to back up tens of gigabytes

The old 5 GB check ran after synchronization selected files requiring backup. A stale archive hash database could put current game archives in that selection. Start with **Preview changes → Dry run**. Inspect the classification and backup reason for each large file. Smart Backup will only skip verified originals when the plan safely preserves them on disk. A matching directory or file extension is insufficient evidence.

If the files are legitimate unverified content, check the volume configured under **Settings → General → Storage Location**. The backup estimate budgets for container overhead and assumes that compression may save little space. Free enough space for the backup and allow extra room on the game volume for extracted files.

To configure the cap or get a detailed report, run the following from the folder containing the fork executable. The sample loadout name is `Cyberpunk 2077`. Prefer the loadout ID from `loadouts list` if names are duplicated. Use the `as-main` prefix with the desktop app closed to run the command without launching the GUI.

```powershell
.\NexusMods.App.exe loadouts list
.\NexusMods.App.exe loadout preview --loadout "Cyberpunk 2077"
.\NexusMods.App.exe backup set-limit --maximum-gib 0
```

Change `0` to a positive GiB value to set an explicit limit. The current snapshot is scanned again during synchronization. Previewing a switch away from another active loadout is limited because switching first restores a different state. Preview the active loadout and use Full or Smart when the switch requires protection.

## Refresh the Cyberpunk 2077 baseline

Close Cyberpunk 2077 and allow Steam or GOG to finish any updates. Choose a Cyberpunk loadout whose store installation the app detects. Run the refresh from the portable or installed application directory.

```powershell
.\NexusMods.App.exe cyberpunk baseline refresh --loadout "Cyberpunk 2077"
```

- **Steam.** The app tries the local Steam depot cache. For a separate library or cache, specify `--steam-manifests "C:\Program Files (x86)\Steam\depotcache"`. To allow a missing manifest to be fetched from Steam for the current public build, add `--steam-branch public`. The CLI can prompt for Steam QR sign-in.
- **GOG.** The app uses the detected build and DLC identifiers to fetch public GOG depot metadata. The baseline refresh does not need a GOG login. Installations that lack a verifiable store build ID remain unclassified.
- **Separate clean copy.** Add `--clean-source "D:\Clean\Cyberpunk 2077"` to hash a store-verified reference of the same installed version and DLC. The refresh still checks every candidate against the selected store manifest.

The refresh reads game files and writes a baseline to `%LOCALAPPDATA%\NexusMods.App\Cyberpunk2077Baseline`. It verifies eligible files individually in `archive/pc/content/` and `archive/pc/ep1/`, including Phantom Liberty. Files outside that scope can still match the app's existing current-store hash records. A store update, DLC change or installation identity change invalidates the previous local baseline. Run the refresh again and inspect a fresh dry run. If metadata is unavailable or a file differs from its manifest, synchronization continues to treat unverified content conservatively.

## Disabled Backup blocks an overwrite or deletion

Review the warning when you save Disabled Backup. Select Smart or Full to keep recovery copies. If you have an independent copy and intend to proceed without a new backup, review the entire preview and use its authorization token for that specific plan.

```powershell
.\NexusMods.App.exe loadout preview --loadout "Cyberpunk 2077"
.\NexusMods.App.exe loadout synchronize --loadout "Cyberpunk 2077" --authorize-unprotected TOKEN
```

Replace `TOKEN` with the printed token. A different file state or destructive plan requires a new preview. Restore operations can refuse an unprotected change and require Full or Smart. A revision cannot recreate file contents that were never backed up. Disabled Backup pauses automatic REDmod deployment because the external tool can rewrite its generated cache outside the synchronization plan. Switch to Smart or Full to resume automatic deployment.

## Recover or return to an earlier version

1. Stop synchronization and close the game. Keep the current database, archive folders, game files and logs available. In a failed apply, some operations may already have run. Review a new dry run with Smart or Full.
2. To restore a prior loadout revision, list revisions with `loadout revisions --loadout "Cyberpunk 2077"` and select the intended revision with `loadout revert --loadout "Cyberpunk 2077" --revisionNumber NUMBER`. Review the dry run for that revision before applying it.
3. If an original archive is missing and unavailable in the file store, use a matching independently verified copy or the store's repair tool after safeguarding manual mods and configuration. Rebuild the baseline if the repair changes the installed build.
4. To roll back the application, close both builds and switch the binaries. If restoring a pre-migration snapshot, keep a copy of the current data, restore the database, settings and archives from the same snapshot, and reconcile any game changes with a dry run. Retain the previous game build's data and independent backups until the rollback is verified.

If Nexus login, downloads or collections fail, check the relevant Nexus service and your account separately. This fork uses the existing Nexus APIs for those features. Local mod data and baseline refresh work independently of the archived upstream game hash publisher.

## Windows install or CI failure

Verify the SHA-256 of the downloaded package and extract all files before launching the portable app. Keep Windows security checks enabled. Use a package from a successful run on the intended commit. For build failures, inspect the first failing step and download the available `windows-test-results` artifact. Confirm that Actions is enabled in the fork and that the run used the SDK pinned by `global.json`. [Build and release instructions](BUILD.md)
