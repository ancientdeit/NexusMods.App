using NexusMods.Abstractions.Games.FileHashes;
using NexusMods.Abstractions.Loadouts.Synchronizers.Rules;
using NexusMods.Paths;

namespace NexusMods.Abstractions.Loadouts.Synchronizers;

internal static class BackupPolicy
{
    internal readonly record struct Decision(Actions Actions, string Classification, string? BackupReason, string? SkipReason, bool RequiresAuthorization);

    internal static Decision PlanFile(BackupMode mode, SyncNode node, GameFileRecord? expected, bool archived)
    {
        var actions = node.Actions;
        var original = node.HaveDisk && expected is { } known && node.Disk.Hash == known.Hash && node.Disk.Size == known.Size;
        var classification = !node.HaveDisk ? "Missing" : original ? "Verified original game file" :
            expected.HasValue ? "Modified game file" : archived ? "Archived file" : "External or unknown file";
        var destructive = node.HaveDisk && WritesDisk(actions);
        var needsBackup = node.HaveDisk && !archived && (actions.HasFlag(Actions.BackupFile) || destructive || actions.HasFlag(Actions.IngestFromDisk));
        actions &= ~Actions.BackupFile;

        if (mode == BackupMode.Smart && original)
        {
            // Store updates can leave an older game hash in a loadout or restore target.
            if (node.SourceItemType != LoadoutSourceItemType.Loadout || !destructive)
                return new Decision(Actions.DoNothing, classification, null, "Verified original is preserved on disk.", false);
        }

        if (!needsBackup)
        {
            var reason = archived ? "The current content is already in the file store." : null;
            return new Decision(actions, classification, null, reason, false);
        }

        if (mode == BackupMode.Disabled)
        {
            if (destructive)
                return new Decision(actions, classification, null, "Backup is disabled. A matching plan token is required for this write.", true);

            // Ingest creates an archive-backed loadout item. Without a backup that item would be unrestorable.
            actions &= ~Actions.IngestFromDisk;
            if (actions == 0) actions = Actions.DoNothing;
            return new Decision(actions, classification, null, "Backup is disabled. The unarchived file remains on disk.", false);
        }

        var backupReason = destructive ? "Keep a restore copy before changing the current file." :
            "Keep a restore copy of externally supplied content.";
        return new Decision(actions | Actions.BackupFile, classification, backupReason, null, false);
    }

    internal static bool WritesDisk(Actions actions) => (actions & (Actions.DeleteFromDisk | Actions.ExtractToDisk | Actions.WriteIntrinsic)) != 0;

    internal static Size EstimateBackupSpace(Size size, int fileCount)
    {
        if (size == Size.Zero && fileCount == 0) return Size.Zero;
        // Budget for incompressible files and container metadata without claiming a compression ratio.
        return size + Size.From(size.Value / 50) + Size.MB + Size.From((ulong)fileCount * 1024);
    }

    internal static string? CheckSpace(Size backupSize, int fileCount, int maximumGiB, Size? available)
    {
        if (fileCount == 0) return null;
        var maximum = Size.From((ulong)Math.Max(0, maximumGiB) * 1024 * 1024 * 1024);
        if (maximumGiB > 0 && backupSize > maximum)
            return $"Backup requires {backupSize} for {fileCount} files. Increase the configured backup limit of {maximum} or free up space and use the disk-space-only limit.";
        if (available is null)
            return "The backup volume's available space could not be determined. Confirm the storage location is accessible.";
        var required = EstimateBackupSpace(backupSize, fileCount);
        return available.Value < required ? $"The backup volume has {available} available. Allow at least {required} for this backup." : null;
    }
}
