using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using NexusMods.Abstractions.Games.FileHashes;
using NexusMods.Abstractions.Loadouts;
using NexusMods.Abstractions.Loadouts.Synchronizers;
using NexusMods.Games.RedEngine.Cyberpunk2077.Emitters;
using NexusMods.Sdk;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Loadouts;
using NexusMods.Sdk.Settings;
using R3;

namespace NexusMods.Games.RedEngine.Cyberpunk2077;

public class Cyberpunk2077Synchronizer : ALoadoutSynchronizer
{
    private Cyberpunk2077Settings _settings;
    
    /// <summary>
    /// Redmod deploys combined mods to the redmod cache folder
    /// </summary>
    private static GamePath RedModCacheFolder => new(LocationId.Game, "r6/cache/modded");
    
    /// <summary>
    /// Redmod stages the scripts in the redmod/scripts folder
    /// </summary>
    private static GamePath RedModScriptsFolder => new(LocationId.Game, "tools/redmod/scripts");
    
    /// <summary>
    /// Redmod stages the tweaks in the redmod/tweaks folder
    /// </summary>
    private static GamePath RedModTweaksFolder => new(LocationId.Game, "tools/redmod/tweaks");
    
    private readonly RedModDeployTool _redModTool;
    private readonly Cyberpunk2077Baseline _baseline;

    protected internal Cyberpunk2077Synchronizer(IServiceProvider provider) : base(provider)
    {
        var settingsManager = provider.GetRequiredService<ISettingsManager>();

        _settings = settingsManager.Get<Cyberpunk2077Settings>();
        settingsManager.GetChanges<Cyberpunk2077Settings>(prependCurrent: false).Subscribe(value => _settings = value);
        _redModTool = provider.GetServices<ITool>().OfType<RedModDeployTool>().First();
        _baseline = provider.GetRequiredService<Cyberpunk2077Baseline>();
    }

    protected override bool UsesSmartBackupByDefault => !_settings.DoFullGameBackup;
    protected override bool RequiresFullDiskHashes => true;

    protected override Task<IReadOnlyDictionary<GamePath, GameFileRecord>> GetVerifiedLocalBaseline(GameInstallation installation, LocatorId[] locatorIds)
        => _baseline.Read(installation, locatorIds);

    protected override bool ShouldPreserveUnrecognizedRestorePath(GamePath path)
        => path.LocationId == LocationId.Game &&
           (path.Path.InFolder("archive/pc/content") || path.Path.InFolder("archive/pc/ep1"));

    public override async Task<Loadout.ReadOnly> Synchronize(Loadout.ReadOnly loadout, SynchronizeLoadoutJob? job)
    {
        loadout = await base.Synchronize(loadout, job);
        if (!MissingRedModEmitter.HasRedMods(loadout, out _, out var numRedModDirs)) return loadout;
        if (EffectiveBackupMode == BackupMode.Disabled)
        {
            Logger.LogWarning("Automatic REDmod deployment is paused because Disabled Backup cannot authorize external tool writes");
            job?.SetStatus("Automatic REDmod deployment paused by Disabled Backup");
            return loadout;
        }
        if (!MissingRedModEmitter.HasRedModToolInstalled(loadout, out _))
        {
            Logger.LogWarning("RedMod tool isn't installed but the loadout contains `{Count}` red mods", numRedModDirs);
            return loadout;
        }

        await _redModTool.Execute(loadout, CancellationToken.None);
        return await base.Synchronize(loadout, job);
    }
}
