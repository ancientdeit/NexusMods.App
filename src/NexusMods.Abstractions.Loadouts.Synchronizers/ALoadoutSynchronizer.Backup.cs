using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NexusMods.Abstractions.Games.FileHashes;
using NexusMods.Abstractions.Loadouts.Synchronizers.Rules;
using NexusMods.Hashing.xxHash3;
using NexusMods.Hashing.xxHash3.Paths;
using NexusMods.Paths;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;
using NexusMods.Sdk.Settings;

namespace NexusMods.Abstractions.Loadouts.Synchronizers;

public partial class ALoadoutSynchronizer
{
    protected virtual bool UsesSmartBackupByDefault => false;
    protected virtual bool RequiresFullDiskHashes => false;
    protected virtual bool ShouldPreserveUnrecognizedRestorePath(GamePath path) => false;

    protected virtual Task<IReadOnlyDictionary<GamePath, GameFileRecord>> GetVerifiedLocalBaseline(GameInstallation installation, LocatorId[] locatorIds) =>
        Task.FromResult<IReadOnlyDictionary<GamePath, GameFileRecord>>(FrozenDictionary<GamePath, GameFileRecord>.Empty);

    protected BackupMode EffectiveBackupMode => ResolveMode(GetBackupSettings());

    private BackupSettings GetBackupSettings() => _serviceProvider.GetRequiredService<ISettingsManager>().Get<BackupSettings>();

    private BackupMode ResolveMode(BackupSettings settings) => settings.Mode == BackupMode.Default
        ? UsesSmartBackupByDefault ? BackupMode.Smart : BackupMode.Full
        : settings.Mode;

    private async Task<Dictionary<GamePath, GameFileRecord>> GetExpectedGameFiles(GameInstallation installation, LocatorId[] locatorIds)
    {
        var expected = new Dictionary<GamePath, GameFileRecord>();
        var ambiguous = new HashSet<GamePath>();
        foreach (var record in _fileHashService.GetGameFiles((installation.LocatorResult.Store, locatorIds)))
        {
            if (!expected.TryAdd(record.Path, record) &&
                (expected[record.Path].Hash != record.Hash || expected[record.Path].Size != record.Size))
                ambiguous.Add(record.Path);
        }
        foreach (var path in ambiguous) expected.Remove(path);

        foreach (var (path, record) in await GetVerifiedLocalBaseline(installation, locatorIds)) expected[path] = record;
        return expected;
    }

    public async Task<SynchronizationPlan> PreviewSynchronization(Loadout.ReadOnly loadout)
    {
        using var syncLock = await _lock.LockAsync();
        loadout = loadout.Rebase();
        var installation = loadout.InstallationInstance;
        var settings = GetBackupSettings();
        if (HasDifferentActiveLoadout(loadout))
        {
            return new SynchronizationPlan(ResolveMode(settings), [], Size.Zero, Size.Zero, null,
                "A different loadout is active. Preview that loadout first. Switching also includes a restore of the game state.", null);
        }

        var previousDisk = GetDiskState(loadout.Installation);
        var result = await _gameLocationsService.IndexGame(installation, previousDisk, GamePathFilter,
            requireFullHashes: RequiresFullDiskHashes);
        var current = previousDisk.ToDictionary(pair => pair.Key, pair => new SyncNodePart
        {
            EntityId = pair.Value.Id,
            Hash = pair.Value.Hash,
            Size = pair.Value.Size,
            LastModifiedTicks = pair.Value.LastModified.UtcTicks,
        });
        foreach (var path in result.RemovedFiles) current.Remove(path);
        foreach (var (path, file) in result.NewFiles.Concat(result.ModifiedFiles))
        {
            current[path] = new SyncNodePart { Hash = file.Hash, Size = file.Size, LastModifiedTicks = file.LastModified.UtcTicks };
        }

        var previous = ((ILoadoutSynchronizer)this).GetPreviouslyAppliedDiskState(loadout.Installation);
        var locatorIds = GetLiveLocatorIds(loadout);
        var expected = await GetExpectedGameFiles(installation, locatorIds);
        var tree = BuildSyncTree(current.Select(pair => new PathPartPair(pair.Key, pair.Value)), previous, loadout);
        ProcessSyncTree(tree);
        return await PlanSynchronization(tree, installation, expected, settings, loadout.Id.ToString());
    }

    public async Task<Loadout.ReadOnly> SynchronizeAuthorized(Loadout.ReadOnly loadout, string authorizationToken, SynchronizeLoadoutJob? job = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorizationToken);
        loadout = loadout.Rebase();
        if (HasDifferentActiveLoadout(loadout))
            throw new InvalidOperationException("An authorization token can be used only for the currently active loadout or when no loadout is active.");

        loadout = await UpdateLocatorIds(loadout);
        var tree = await BuildSyncTree(loadout);
        ProcessSyncTree(tree);
        return await RunLoadoutActions(tree, loadout, job, authorizationToken);
    }

    private static LocatorId[] GetLiveLocatorIds(Loadout.ReadOnly loadout)
    {
        var live = GetLiveLocatorResult(loadout.InstallationInstance);
        return live?.LocatorIds.Distinct().ToArray() ?? loadout.LocatorIds.ToArray();
    }

    private static GameLocatorResult? GetLiveLocatorResult(GameInstallation installation)
    {
        var previous = installation.LocatorResult;
        return previous.Locator.Locate().FirstOrDefault(candidate => candidate.Game.GameId == previous.Game.GameId &&
            candidate.Store == previous.Store && candidate.Path == previous.Path);
    }

    private static bool HasDifferentActiveLoadout(Loadout.ReadOnly loadout) =>
        GameInstallMetadata.LastSyncedLoadout.TryGetValue(loadout.Installation, out var active) && active != loadout.Id;

    private async Task<SynchronizationPlan> PlanSynchronization(
        Dictionary<GamePath, SyncNode> tree,
        GameInstallation installation,
        IReadOnlyDictionary<GamePath, GameFileRecord> expected,
        BackupSettings settings,
        string? scope = null)
    {
        var mode = ResolveMode(settings);
        if (mode is not (BackupMode.Full or BackupMode.Smart or BackupMode.Disabled) || settings.MaximumBackupGiB < 0)
            throw new InvalidOperationException("The configured backup policy or maximum backup size is invalid.");

        List<SynchronizationFilePlan> files = [];
        Dictionary<Hash, Size> backups = [];
        var installSize = Size.Zero;
        var block = mode == BackupMode.Disabled && !settings.AcknowledgeDisabledBackup
            ? "Acknowledge the Disabled Backup warning in Settings before synchronizing."
            : null;
        var destructiveFiles = new List<string>();
        foreach (var (path, item) in tree.OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal))
        {
            var node = item;
            var known = expected.TryGetValue(path, out var record) ? record : (GameFileRecord?)null;
            if (mode == BackupMode.Smart && node.HaveDisk && known is { } original && node.Disk.Hash == original.Hash &&
                node.Disk.Size == original.Size && node.Actions != Actions.DoNothing && !RequiresFullDiskHashes)
            {
                // The ordinary scanner can infer an XXH3 from a partial fingerprint. Never skip on that evidence alone.
                var actual = await installation.Locations.ToAbsolutePath(path).XxHash3Async();
                if (actual != original.Hash)
                    throw new IOException($"File '{path}' differs from its indexed hash. Rescan the game before retrying Smart Backup.");
            }

            var archived = node.HaveDisk && await _fileStore.HaveFile(node.Disk.Hash);
            var shouldPreserve = scope is null && known is null && node.HaveDisk && BackupPolicy.WritesDisk(node.Actions) &&
                (ShouldPreserveUnrecognizedRestorePath(path) || (mode == BackupMode.Smart && !archived));
            var decision = shouldPreserve
                ? new BackupPolicy.Decision(Actions.DoNothing, "External or unknown file", null, "The restore cannot establish which game contents belong at this path.", false)
                : BackupPolicy.PlanFile(mode, node, known, archived);
            if (decision.RequiresAuthorization)
            {
                destructiveFiles.Add($"{path.LocationId}\t{path.Path}\t{node.Disk.Hash.ToHex()}\t{node.Loadout.Hash.ToHex()}\t{node.Disk.Size.Value}\t{(int)decision.Actions}");
            }

            var action = BackupPolicy.WritesDisk(decision.Actions)
                ? decision.Actions.HasFlag(Actions.ExtractToDisk) || decision.Actions.HasFlag(Actions.WriteIntrinsic)
                    ? node.HaveDisk ? "Overwrite" : "Install"
                    : "Delete"
                : "Preserve";
            var skip = decision.SkipReason;
            if (decision.BackupReason is null && decision.Actions.HasFlag(Actions.WarnOfUnableToExtract)) skip = "The desired content is unavailable in the file store.";
            if (decision.BackupReason is null && decision.Actions.HasFlag(Actions.WarnOfConflict)) skip = "Disk and loadout changes conflict. The file remains on disk.";
            if (decision.BackupReason is not null) backups.TryAdd(node.Disk.Hash, node.Disk.Size);
            if (decision.Actions.HasFlag(Actions.ExtractToDisk)) installSize += node.Loadout.Size;
            files.Add(new SynchronizationFilePlan(path, node.HaveDisk ? node.Disk.Size : node.Loadout.Size,
                node.HaveDisk ? node.Disk.Hash : null, known?.Hash ?? (node.HaveLoadout ? node.Loadout.Hash : null),
                decision.Classification, action, decision.BackupReason, skip)
            {
                PlannedHash = decision.Actions.HasFlag(Actions.ExtractToDisk) ? node.Loadout.Hash : null,
            });
            node.Actions = decision.Actions;
            tree[path] = node;
        }

        var backupSize = backups.Values.Sum(size => size);
        var available = backups.Count > 0 ? _fileStore.GetAvailableBackupSpace() : null;
        block ??= BackupPolicy.CheckSpace(backupSize, backups.Count, settings.MaximumBackupGiB, available);
        var token = scope is not null && destructiveFiles.Count > 0
            ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{scope}\n{installation.Locations[LocationId.Game]}\n{string.Join('\n', destructiveFiles)}")))
            : null;
        if (destructiveFiles.Count > 0 && scope is null)
            block ??= "Disabled Backup blocked a restore that would change files without a backup. Select Full or Smart Backup and retry.";
        return new SynchronizationPlan(mode, files, backupSize, installSize, token, block, available)
        {
            BaselineStatus = mode == BackupMode.Smart && expected.Count == 0
                ? "No expected game hashes are available for this installation. Smart Backup will treat unmatched content as unverified."
                : null,
        };
    }

    private void ValidatePlan(SynchronizationPlan plan, string? authorizationToken)
    {
        foreach (var file in plan.Files)
        {
            if (file is { Action: "Preserve", BackupReason: null, SkipReason: null }) continue;
            Logger.LogDebug("Sync {Path} ({Size}), current {CurrentHash}, expected {ExpectedHash}, classification {Classification}, action {Action}, backup {Backup}, skip {Skip}",
                file.Path, file.Size, file.CurrentHash, file.ExpectedHash, file.Classification, file.Action, file.BackupReason, file.SkipReason);
        }
        Logger.LogInformation("Sync policy {Mode}, new backups {BackupSize}, estimated backup storage {BackupSpace}, planned extraction {InstallSize}",
            plan.Mode, plan.BackupSize, plan.EstimatedBackupSpace, plan.EstimatedInstallSize);
        if (plan.BaselineStatus is not null) Logger.LogWarning("{BaselineStatus}", plan.BaselineStatus);
        if (plan.BlockReason is not null) throw new InvalidOperationException(plan.BlockReason);
        if (plan.AuthorizationToken is not null && !string.Equals(authorizationToken, plan.AuthorizationToken, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Disabled Backup blocked unprotected file changes. Preview the loadout and explicitly authorize the current plan in the CLI.");
        if (authorizationToken is not null && plan.AuthorizationToken is null)
            throw new InvalidOperationException("The authorization token no longer matches the synchronization plan. Run a fresh preview.");
    }

    private static async Task ValidateDiskWrite(GameLocations locations, GamePath path, SyncNode node)
    {
        var destination = locations.ToAbsolutePath(path);
        if (!node.HaveDisk)
        {
            if (destination.FileExists) throw new IOException($"A file appeared at '{path}' during synchronization. Preview the updated state and retry.");
            return;
        }
        if (!destination.FileExists || destination.FileInfo.Size != node.Disk.Size || await destination.XxHash3Async() != node.Disk.Hash)
            throw new IOException($"File '{path}' changed during synchronization. Preview the updated state and retry.");
    }
}
