using Microsoft.Extensions.DependencyInjection;
using NexusMods.Abstractions.Cli;
using NexusMods.Networking.Steam.CLI;
using NexusMods.Paths;
using NexusMods.Sdk.Loadouts;
using NexusMods.Sdk.ProxyConsole;

namespace NexusMods.Games.RedEngine.Cyberpunk2077;

internal static class Cyberpunk2077BaselineVerbs
{
    internal static IServiceCollection AddCyberpunk2077BaselineVerbs(this IServiceCollection services) => services
        .AddModule("cyberpunk", "Cyberpunk 2077 management")
        .AddModule("cyberpunk baseline", "Manage the verified local game baseline")
        .AddVerb(() => Refresh);

    [Verb("cyberpunk baseline refresh", "Verify Cyberpunk 2077 archives against store manifests and refresh the local baseline")]
    private static async Task<int> Refresh(
        [Injected] IRenderer renderer,
        [Injected] Cyberpunk2077Baseline baseline,
        [Option("l", "loadout", "Cyberpunk 2077 loadout")] Loadout.ReadOnly loadout,
        [Option("c", "clean-source", "Optional clean reference installation directory", true)] string? cleanSource,
        [Option("s", "steam-manifests", "Optional trusted Steam depotcache directory", true)] string? steamManifests,
        [Option("b", "steam-branch", "Fetch missing Steam manifests for this branch, typically public. Steam authentication may be required", true)] string? steamBranch,
        [Injected] CancellationToken token)
    {
        var installation = loadout.InstallationInstance;
        if (installation.Game.GameId != Cyberpunk2077Game.GameId)
        {
            await renderer.Error("Select a Cyberpunk 2077 loadout.");
            return 1;
        }

        var fileSystem = installation.LocatorResult.Path.FileSystem;
        try
        {
            await renderer.TextLine("Verifying archives. Reading the game files can take several minutes.");
            if (!string.IsNullOrWhiteSpace(steamBranch)) RenderingAuthenticationHandler.Renderer = renderer;
            var count = await baseline.Refresh(
                installation,
                string.IsNullOrWhiteSpace(cleanSource) ? null : fileSystem.FromUnsanitizedFullPath(cleanSource),
                string.IsNullOrWhiteSpace(steamManifests) ? null : fileSystem.FromUnsanitizedFullPath(steamManifests),
                steamBranch,
                token);
            await renderer.TextLine("Saved a baseline of {0} verified Cyberpunk 2077 archives.", count);
            return 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await renderer.Error(exception, "Baseline refresh failed. {0}", exception.Message);
            return 1;
        }
    }
}
