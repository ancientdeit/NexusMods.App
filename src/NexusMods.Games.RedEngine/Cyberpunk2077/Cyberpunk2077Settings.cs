using NexusMods.Sdk.Settings;

namespace NexusMods.Games.RedEngine.Cyberpunk2077;

public class Cyberpunk2077Settings : ISettings
{
    /// <summary>
    /// Retains the previous Full Backup preference when the synchronization policy uses the game default.
    /// </summary>
    public bool DoFullGameBackup { get; set; } = false;
    
    public static ISettingsBuilder Configure(ISettingsBuilder settingsBuilder)
    {
        return settingsBuilder.ConfigureProperty(
            x => x.DoFullGameBackup,
            new PropertyOptions<Cyberpunk2077Settings, bool>
            {
                Section = Sections.Experimental,
                DisplayName = "Use Full Backup for Cyberpunk 2077",
                DescriptionFactory = _ => "Preserves the previous Full Backup preference when the synchronization backup policy uses Game default.",
            },
            new BooleanContainerOptions()
        );
    }
}
