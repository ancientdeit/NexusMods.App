using FluentAssertions;
using NexusMods.Games.TestFramework;
using NexusMods.Sdk.Games;

namespace NexusMods.Games.RedEngine.Tests;

public class Cyberpunk2077SynchronizerTests(IServiceProvider serviceProvider) : AGameTest<Cyberpunk2077.Cyberpunk2077Game>(serviceProvider)
{
    [Theory]
    [InlineData("archive/pc/content/basegame_1_engine.archive")]
    [InlineData("archive/pc/ep1/ep1_1_nightcity.archive")]
    [InlineData("archive/pc/content/manual-mod.archive")]
    public void ArchivePathsNeverBypassBackupByDirectoryAlone(string path)
    {
        Synchronizer.IsIgnoredBackupPath(new GamePath(LocationId.Game, path)).Should().BeFalse();
    }
}
