using System.Collections.Immutable;
using System.IO.Hashing;
using System.Security.Cryptography;
using DynamicData.Kernel;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NexusMods.Abstractions.GOG;
using NexusMods.Abstractions.GOG.DTOs;
using NexusMods.Abstractions.GOG.Values;
using NexusMods.Games.RedEngine.Cyberpunk2077;
using NexusMods.Paths;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Hashes;
using NexusMods.Sdk.IO;
using NexusMods.Sdk.NexusModsApi;
using NSubstitute;
using Xunit;

namespace NexusMods.Games.RedEngine.Tests;

public class Cyberpunk2077BaselineTests
{
    private sealed class TestGame : IGameData
    {
        public GameId GameId => Cyberpunk2077Game.GameId;
        public StoreIdentifiers StoreIdentifiers => new(GameId);
        public string DisplayName => Cyberpunk2077Game.DisplayName;
        public Optional<NexusModsGameId> NexusModsGameId => Cyberpunk2077Game.NexusModsGameId;
        public IStreamFactory IconImage => throw new NotSupportedException();
        public IStreamFactory TileImage => throw new NotSupportedException();
        public ImmutableDictionary<LocationId, AbsolutePath> GetLocations(IFileSystem fs, GameLocatorResult result)
            => ImmutableDictionary<LocationId, AbsolutePath>.Empty.Add(LocationId.Game, result.Path);
        public GamePath GetPrimaryFile(GameInstallation installation) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("archive/pc/content/basegame_1_engine.archive", true)]
    [InlineData("archive\\pc\\ep1\\ep1_1_nightcity.archive", true)]
    [InlineData("archive/pc/ep1/../mod/untrusted.archive", false)]
    [InlineData("archive/pc/ep10/untrusted.archive", false)]
    [InlineData("archive/pc/mod/manual.archive", false)]
    [InlineData("archive/pc/content/config.json", false)]
    [InlineData("archive/pc/content/config.json:stream.archive", false)]
    public void OnlyArchiveCandidatesInTheBaseGameAndPhantomLibertyDirectories(string path, bool supported)
    {
        Cyberpunk2077Baseline.TryGetArchivePath(path, out _).Should().Be(supported);
    }

    [Fact]
    public void AGameOrDlcUpdateInvalidatesTheStoredBaseline()
    {
        var baseline = new Cyberpunk2077Baseline.Snapshot(Cyberpunk2077Baseline.FormatVersion, ["1234", "5678"],
            [new Cyberpunk2077Baseline.VerifiedArchive("archive/pc/ep1/ep1_1_nightcity.archive", 1, 123)]);

        Cyberpunk2077Baseline.MatchesBuild(baseline, ["1234", "5678"]).Should().BeTrue();
        Cyberpunk2077Baseline.MatchesBuild(baseline, ["1234", "9876"]).Should().BeFalse();
        Cyberpunk2077Baseline.MatchesBuild(baseline, ["1234"]).Should().BeFalse();
        Cyberpunk2077Baseline.MatchesBuild(baseline, []).Should().BeFalse();
        Cyberpunk2077Baseline.MatchesBuild(baseline with { Format = 0 }, ["1234", "5678"]).Should().BeFalse();
    }

    [Fact]
    public async Task SteamVerifiesAllBytesBeforeAcceptingAnArchive()
    {
        var original = new byte[] { 1, 2, 3, 4, 5 };
        var modified = new byte[] { 1, 2, 9, 4, 5 };
        var expected = new Cyberpunk2077Baseline.ManifestArchive("archive/pc/content/basegame_1_engine.archive",
            HashAlgorithmName.SHA1, [new Cyberpunk2077Baseline.ManifestChunk((ulong)original.Length, SHA1.HashData(original))]);

        await using var originalStream = new MemoryStream(original);
        var verified = await Cyberpunk2077Baseline.VerifyArchive(originalStream, expected, CancellationToken.None);
        verified.Should().Be(new Cyberpunk2077Baseline.VerifiedArchive(expected.Path, (ulong)original.Length, XxHash3.HashToUInt64(original)));
        await using var modifiedStream = new MemoryStream(modified);
        (await Cyberpunk2077Baseline.VerifyArchive(modifiedStream, expected, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task GogVerifiesEachPhantomLibertyChunk()
    {
        var header = new byte[] { 1, 2, 3 };
        var tail = new byte[] { 4, 5 };
        var expected = new Cyberpunk2077Baseline.ManifestArchive("archive/pc/ep1/ep1_1_nightcity.archive",
            HashAlgorithmName.MD5,
            [
                new Cyberpunk2077Baseline.ManifestChunk((ulong)header.Length, MD5.HashData(header)),
                new Cyberpunk2077Baseline.ManifestChunk((ulong)tail.Length, MD5.HashData(tail)),
            ]);

        byte[] officialFile = [..header, ..tail];
        await using var original = new MemoryStream(officialFile);
        var verified = await Cyberpunk2077Baseline.VerifyArchive(original, expected, CancellationToken.None);
        verified.Should().Be(new Cyberpunk2077Baseline.VerifiedArchive(expected.Path, (ulong)officialFile.Length, XxHash3.HashToUInt64(officialFile)));
        await using var modified = new MemoryStream([1, 2, 3, 4, 99]);
        (await Cyberpunk2077Baseline.VerifyArchive(modified, expected, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task GogRefreshPersistsOnlyVerifiedArchivesAndRejectsAnUpdatedBuild()
    {
        var temporaryDirectory = Directory.CreateTempSubdirectory("nexus-baseline-");
        try
        {
            var root = FileSystem.Shared.FromUnsanitizedFullPath(temporaryDirectory.FullName);
            var gameRoot = root / "game";
            const string officialPath = "archive/pc/ep1/ep1_1_nightcity.archive";
            const string modPath = "archive/pc/ep1/manual-mod.archive";
            Directory.CreateDirectory((gameRoot / "archive/pc/ep1").GetFullPath());
            byte[] officialBytes = [1, 2, 3];
            byte[] modBytes = [8, 9];
            await File.WriteAllBytesAsync((gameRoot / officialPath).GetFullPath(), officialBytes);
            await File.WriteAllBytesAsync((gameRoot / modPath).GetFullPath(), modBytes);

            var locator = Substitute.For<IGameLocator>();
            var game = new TestGame();
            var baseProductId = ProductId.From(1423049311);
            var dlc = ProductId.From(1256837418);
            LocatorId[] ids = [LocatorId.From("1234"), LocatorId.From(dlc.Value.ToString())];
            locator.Locate().Returns(_ =>
            [
                new GameLocatorResult
                {
                    Game = game, Store = GameStore.GOG, StoreIdentifier = baseProductId.Value.ToString(),
                    Locator = locator, LocatorIds = [..ids], Path = gameRoot,
                },
            ]);
            var installed = locator.Locate().Single();
            var installation = new GameInstallation(installed, GameLocations.Create(game.GetLocations(FileSystem.Shared, installed)));

            var fileSystem = Substitute.For<IFileSystem>();
            fileSystem.OS.Returns(FileSystem.Shared.OS);
            fileSystem.GetKnownPath(Arg.Any<KnownPath>()).Returns(root / "app-data");
            var client = Substitute.For<IClient>();
            var build = new Build
            {
                BuildId = BuildId.From(1234), ProductId = baseProductId, OS = "windows", VersionName = "test",
                Link = new Uri("https://cdn.gog.com/test"), Tags = [],
            };
            client.GetBuilds(baseProductId, OS.windows, CancellationToken.None, publicOnly: true).Returns([build]);
            var depot = new BuildDetailsDepot { ProductId = dlc, Manifest = "manifest", Size = Size.Zero, CompressedSize = Size.Zero };
            client.GetBuildDetails(build, CancellationToken.None).Returns(new BuildDetails
                { BuildId = build.BuildId, BaseProductId = baseProductId, Depots = [depot] });
            client.GetDepot(depot, CancellationToken.None).Returns(new DepotInfo
            {
                Items =
                [
                    new DepotItem
                    {
                        Path = officialPath, Type = DepotItemType.DepotFile,
                        Chunks =
                        [
                            new Chunk { Size = Size.From((ulong)officialBytes.Length), Md5 = Md5Value.From(MD5.HashData(officialBytes)), CompressedSize = Size.Zero, CompressedMd5 = default },
                        ],
                    },
                ],
            });

            using var services = new ServiceCollection().AddSingleton(client).BuildServiceProvider();
            var baseline = new Cyberpunk2077Baseline(services, fileSystem, NullLogger<Cyberpunk2077Baseline>.Instance);
            (await baseline.Refresh(installation, null, null, null, CancellationToken.None)).Should().Be(1);
            var saved = await baseline.Read(installation, ids);
            saved.Keys.Should().ContainSingle(path => path == new GamePath(LocationId.Game, officialPath));
            (await File.ReadAllBytesAsync((gameRoot / modPath).GetFullPath())).Should().Equal(modBytes);

            ids = [LocatorId.From("4321"), LocatorId.From(dlc.Value.ToString())];
            (await baseline.Read(installation, installed.LocatorIds.ToArray())).Should().BeEmpty();
        }
        finally
        {
            temporaryDirectory.Delete(recursive: true);
        }
    }
}
