namespace NexusMods.Abstractions.Loadouts.Synchronizers;

public static class SynchronizationPlanText
{
    public static IEnumerable<string> Summary(SynchronizationPlan plan)
    {
        yield return $"Backup policy: {plan.Mode}";
        yield return $"Back up: {plan.Files.Count(file => file.BackupReason is not null)}";
        yield return $"Install: {plan.Files.Count(file => file.Action == "Install")}";
        yield return $"Overwrite: {plan.Files.Count(file => file.Action == "Overwrite")}";
        yield return $"Delete: {plan.Files.Count(file => file.Action == "Delete")}";
        yield return $"Preserve: {plan.Files.Count(file => file.Action == "Preserve")}";
        yield return $"Total backup size: {plan.BackupSize}";
        yield return $"Estimated backup space: {plan.EstimatedBackupSpace}";
        yield return $"Estimated installation space: {plan.EstimatedInstallSize}";
        if (plan.BackupSpaceAvailable is { } availableSpace)
            yield return $"Available backup space: {availableSpace}";
        if (plan.BaselineStatus is { } baselineStatus) yield return baselineStatus;
        if (plan.BlockReason is { } blockReason)
            yield return $"Blocked: {blockReason}";
    }

    public static IEnumerable<string> Files(SynchronizationPlan plan)
    {
        foreach (var file in plan.Files)
        {
            yield return $"{file.Action}: {file.Path} ({file.Size}, {file.Classification})";
            yield return $"  Current hash: {file.CurrentHash?.ToString() ?? "(none)"}";
            yield return $"  Expected hash: {file.ExpectedHash?.ToString() ?? "(none)"}";
            if (file.PlannedHash is { } plannedHash && plannedHash != file.ExpectedHash) yield return $"  Incoming hash: {plannedHash}";
            if (file.BackupReason is { } backupReason) yield return $"  Backup: {backupReason}";
            if (file.SkipReason is { } skipReason) yield return $"  Skip backup: {skipReason}";
        }
    }
}
