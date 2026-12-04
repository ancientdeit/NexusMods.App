using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Games.TestFramework;
using NexusMods.Hashing.xxHash3;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Settings;
using Xunit.Abstractions;

namespace NexusMods.DataModel.Synchronizer.Tests;

public class BackupPolicyIntegrationTests(ITestOutputHelper helper) : ACyberpunkIsolatedGameTest<BackupPolicyIntegrationTests>(helper)
{
    [Fact]
    public async Task PreviewPreservesDiskAndDatabaseThenNormalSyncArchivesManualMod()
    {
        var loadout = await CreateLoadout();
        var manualMod = new GamePath(LocationId.Game, "archive/pc/ep1/manual.archive");
        var file = GameInstallation.Locations.ToAbsolutePath(manualMod);
        file.Parent.CreateDirectory();
        const string contents = "user supplied archive";
        await file.WriteAllTextAsync(contents);
        var before = Connection.Db.BasisTxId;

        var preview = await Synchronizer.PreviewSynchronization(loadout);

        Assert.Equal(BackupMode.Smart, preview.Mode);
        Assert.Null(preview.BlockReason);
        var entry = Assert.Single(preview.Files, filePlan => filePlan.Path == manualMod);
        Assert.Equal("Preserve", entry.Action);
        Assert.Equal("External or unknown file", entry.Classification);
        Assert.NotNull(entry.BackupReason);
        Assert.Equal(contents, await file.ReadAllTextAsync());
        Assert.Equal(before, Connection.Db.BasisTxId);
        Assert.False(await FileStore.HaveFile(contents.xxHash3AsUtf8()));

        await Synchronizer.Synchronize(loadout);
        Assert.Equal(contents, await file.ReadAllTextAsync());
        Assert.True(await FileStore.HaveFile(contents.xxHash3AsUtf8()));
    }

    [Fact]
    public async Task DisabledPreservesManualChangesAndBlocksUnacknowledgedPolicy()
    {
        var loadout = await CreateLoadout();
        var settings = ServiceProvider.GetRequiredService<ISettingsManager>();
        var manualMod = new GamePath(LocationId.Game, "archive/pc/ep1/manual.archive");
        var file = GameInstallation.Locations.ToAbsolutePath(manualMod);
        file.Parent.CreateDirectory();
        const string contents = "unprotected archive";
        await file.WriteAllTextAsync(contents);

        settings.Set(new BackupSettings { Mode = BackupMode.Disabled });
        Assert.NotNull((await Synchronizer.PreviewSynchronization(loadout)).BlockReason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Synchronizer.Synchronize(loadout));

        settings.Set(new BackupSettings { Mode = BackupMode.Disabled, AcknowledgeDisabledBackup = true });
        var preview = await Synchronizer.PreviewSynchronization(loadout);
        Assert.Null(preview.BlockReason);
        var entry = Assert.Single(preview.Files, filePlan => filePlan.Path == manualMod);
        Assert.Null(entry.BackupReason);
        Assert.NotNull(entry.SkipReason);
        await Synchronizer.Synchronize(loadout);
        Assert.Equal(contents, await file.ReadAllTextAsync());
        Assert.False(await FileStore.HaveFile(contents.xxHash3AsUtf8()));
    }

    [Fact]
    public async Task DisabledRequiresAuthorizationForTheCurrentPlannedOverwrite()
    {
        var loadout = await CreateLoadout();
        var settings = ServiceProvider.GetRequiredService<ISettingsManager>();
        settings.Set(new BackupSettings { Mode = BackupMode.Disabled, AcknowledgeDisabledBackup = true });
        const string relativePath = "archive/pc/mod/manual.archive";
        var gamePath = new GamePath(LocationId.Game, relativePath);
        var file = GameInstallation.Locations.ToAbsolutePath(gamePath);
        file.Parent.CreateDirectory();
        const string original = "external content";
        await file.WriteAllTextAsync(original);
        loadout = await Synchronizer.Synchronize(loadout);

        using (var tx = Connection.BeginTransaction())
        {
            await AddModAsync(tx, [relativePath], loadout, "Replacement mod");
            await tx.Commit();
        }

        var plan = await Synchronizer.PreviewSynchronization(loadout);
        Assert.Null(plan.BlockReason);
        Assert.NotNull(plan.AuthorizationToken);
        Assert.Equal("Overwrite", Assert.Single(plan.Files, entry => entry.Path == gamePath).Action);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Synchronizer.Synchronize(loadout));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Synchronizer.SynchronizeAuthorized(loadout, "incorrect"));
        Assert.Equal(original, await file.ReadAllTextAsync());

        await file.WriteAllTextAsync("different external content");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Synchronizer.SynchronizeAuthorized(loadout, plan.AuthorizationToken));
        Assert.Equal("different external content", await file.ReadAllTextAsync());

        await file.WriteAllTextAsync(original);
        await Synchronizer.SynchronizeAuthorized(loadout, plan.AuthorizationToken);
        Assert.Equal(relativePath, await file.ReadAllTextAsync());
        Assert.False(await FileStore.HaveFile(original.xxHash3AsUtf8()));
    }
}
