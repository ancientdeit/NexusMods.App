using NexusMods.Sdk.Settings;

namespace NexusMods.Abstractions.Loadouts.Synchronizers;

public enum BackupMode
{
    Default,
    Full,
    Smart,
    Disabled,
}

public record BackupSettings : ISettings
{
    public BackupMode Mode { get; set; }

    /// <summary>
    /// The maximum uncompressed backup size in GiB. Zero uses the available disk space.
    /// </summary>
    public int MaximumBackupGiB { get; set; }

    public bool AcknowledgeDisabledBackup { get; set; }

    public static ISettingsBuilder Configure(ISettingsBuilder settingsBuilder)
    {
        return settingsBuilder.ConfigureProperty(
            x => x.Mode,
            new PropertyOptions<BackupSettings, BackupMode>
            {
                Section = Sections.Advanced,
                DisplayName = "Synchronization backup policy",
                DescriptionFactory = mode => mode switch
                {
                    BackupMode.Default => "Use Smart Backup for Cyberpunk 2077 and Full Backup for other games. Existing Cyberpunk full-backup preferences are honored.",
                    BackupMode.Full => "Back up files selected for protection by synchronization.",
                    BackupMode.Smart => "Skip verified originals that synchronization can safely preserve. Back up files with unverified contents.",
                    BackupMode.Disabled => "**Warning:** Synchronization creates no new backups. Deleting or replacing unprotected files requires separate authorization for each plan.",
                    _ => "Select a supported synchronization backup policy.",
                },
            },
            SingleValueMultipleChoiceContainerOptions.Create(
                EqualityComparer<BackupMode>.Default,
                Enum.GetValues<BackupMode>(),
                mode => mode switch
                {
                    BackupMode.Default => "Game default",
                    BackupMode.Full => "Full Backup",
                    BackupMode.Smart => "Smart Backup",
                    BackupMode.Disabled => "Disabled Backup",
                    _ => mode.ToString(),
                }
            )
        );
    }
}
