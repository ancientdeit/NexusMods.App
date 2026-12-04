using NexusMods.Hashing.xxHash3;
using NexusMods.Paths;
using NexusMods.Sdk.Games;

namespace NexusMods.Abstractions.Loadouts.Synchronizers;

public sealed record SynchronizationFilePlan(
    GamePath Path,
    Size Size,
    Hash? CurrentHash,
    Hash? ExpectedHash,
    string Classification,
    string Action,
    string? BackupReason,
    string? SkipReason)
{
    public Hash? PlannedHash { get; init; }
}

public sealed record SynchronizationPlan(
    BackupMode Mode,
    IReadOnlyList<SynchronizationFilePlan> Files,
    Size BackupSize,
    Size EstimatedInstallSize,
    string? AuthorizationToken,
    string? BlockReason,
    Size? BackupSpaceAvailable)
{
    public string? BaselineStatus { get; init; }

    public Size EstimatedBackupSpace => BackupPolicy.EstimateBackupSpace(BackupSize, Files.Where(file => file.BackupReason is not null).DistinctBy(file => file.CurrentHash).Count());
}
