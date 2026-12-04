using NexusMods.Abstractions.Games.FileHashes;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Abstractions.Loadouts.Synchronizers.Rules;
using NexusMods.Hashing.xxHash3;
using NexusMods.Paths;
using NexusMods.Sdk.Games;

namespace NexusMods.DataModel.Synchronizer.Tests;

public class BackupPolicyTests
{
    [Theory]
    [InlineData(6, 1)]
    [InlineData(83, 10)]
    public void FullBackupSupportsLargePlans(int gibibytes, int fileCount)
    {
        var size = Size.From((ulong)gibibytes * 1024 * 1024 * 1024);
        var available = Size.From(100UL * 1024 * 1024 * 1024);
        Assert.Null(BackupPolicy.CheckSpace(size, fileCount, maximumGiB: 0, available));
        Assert.Null(BackupPolicy.CheckSpace(size, fileCount, maximumGiB: 90, available));
        Assert.NotNull(BackupPolicy.CheckSpace(size, fileCount, maximumGiB: 5, available));
        Assert.NotNull(BackupPolicy.CheckSpace(size, fileCount, maximumGiB: 0, available: size));
        Assert.NotNull(BackupPolicy.CheckSpace(size, fileCount, maximumGiB: 0, available: null));
    }

    [Theory]
    [InlineData("archive/pc/content/basegame_1.archive")]
    [InlineData("archive/pc/ep1/ep1_1.archive")]
    public void SmartPreservesVerifiedOriginalFromAStaleLoadout(string path)
    {
        var node = DiskFile(Actions.BackupFile | Actions.DeleteFromDisk | Actions.ExtractToDisk);
        node.SourceItemType = LoadoutSourceItemType.Game;
        node.Loadout = File(2);
        var decision = BackupPolicy.PlanFile(BackupMode.Smart, node, Original(path, node.Disk), archived: false);
        Assert.Equal(Actions.DoNothing, decision.Actions);
        Assert.Null(decision.BackupReason);
        Assert.NotNull(decision.SkipReason);
    }

    [Theory]
    [InlineData("archive/pc/content/basegame_1.archive", true)]
    [InlineData("archive/pc/ep1/extra_mod.archive", false)]
    [InlineData("r6/config/settings.json", false)]
    public void SmartBacksUpUnknownOrModifiedFiles(string path, bool knownPath)
    {
        var node = DiskFile(Actions.BackupFile | Actions.IngestFromDisk);
        GameFileRecord? expected = knownPath ? Original(path, File(2)) : null;
        var decision = BackupPolicy.PlanFile(BackupMode.Smart, node, expected, archived: false);
        Assert.Equal(node.Actions, decision.Actions);
        Assert.NotNull(decision.BackupReason);
    }

    [Fact]
    public void SmartBacksUpOriginalBeforeInstallingAnExplicitModReplacement()
    {
        var node = DiskFile(Actions.DeleteFromDisk | Actions.ExtractToDisk);
        node.SourceItemType = LoadoutSourceItemType.Loadout;
        var decision = BackupPolicy.PlanFile(BackupMode.Smart, node, Original("archive/pc/content/basegame_1.archive", node.Disk), archived: false);
        Assert.Equal(node.Actions | Actions.BackupFile, decision.Actions);
    }

    [Fact]
    public void DisabledRequiresAuthorizationForUnprotectedWritesAndPreservesUnarchivedExternalFiles()
    {
        var unarchived = DiskFile(Actions.BackupFile | Actions.IngestFromDisk);
        var keep = BackupPolicy.PlanFile(BackupMode.Disabled, unarchived, null, archived: false);
        Assert.Equal(Actions.DoNothing, keep.Actions);
        Assert.False(keep.RequiresAuthorization);

        var destructive = DiskFile(Actions.BackupFile | Actions.DeleteFromDisk | Actions.ExtractToDisk);
        var decision = BackupPolicy.PlanFile(BackupMode.Disabled, destructive, null, archived: false);
        Assert.True(decision.RequiresAuthorization);
        Assert.False(decision.Actions.HasFlag(Actions.BackupFile));

        var protectedWrite = BackupPolicy.PlanFile(BackupMode.Disabled, destructive, null, archived: true);
        Assert.False(protectedWrite.RequiresAuthorization);
    }

    private static SyncNode DiskFile(Actions actions) => new() { Disk = File(1), Actions = actions };

    private static SyncNodePart File(ulong hash) => new() { Hash = Hash.From(hash), Size = Size.From(123), LastModifiedTicks = 0 };

    private static GameFileRecord Original(string path, SyncNodePart file) => new()
    {
        Path = new GamePath(LocationId.Game, RelativePath.FromUnsanitizedInput(path)),
        Hash = file.Hash,
        MinimalHash = file.Hash,
        Size = file.Size,
    };
}
