using System.Buffers;
using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NexusMods.Abstractions.Games.FileHashes;
using NexusMods.Abstractions.GOG.Values;
using NexusMods.Abstractions.Steam;
using NexusMods.Abstractions.Steam.Values;
using NexusMods.Hashing.xxHash3;
using NexusMods.Paths;
using NexusMods.Sdk;
using NexusMods.Sdk.Games;
using NexusMods.Sdk.Hashes;
using SteamKit2;
using GogClient = NexusMods.Abstractions.GOG.IClient;

namespace NexusMods.Games.RedEngine.Cyberpunk2077;

/// <summary>
/// Stores a read-only view of verified game archives outside both the game and the loadout database.
/// </summary>
internal sealed class Cyberpunk2077Baseline(IServiceProvider services, IFileSystem fileSystem, ILogger<Cyberpunk2077Baseline> logger)
{
    internal const int FormatVersion = 1;
    private static readonly IReadOnlyDictionary<GamePath, GameFileRecord> Empty = new Dictionary<GamePath, GameFileRecord>();

    internal sealed record Snapshot(int Format, string[] LocatorIds, VerifiedArchive[] Archives);
    internal sealed record VerifiedArchive(string Path, ulong Size, ulong Hash);
    internal sealed record ManifestChunk(ulong Size, byte[] Digest);
    internal sealed record ManifestArchive(string Path, HashAlgorithmName Algorithm, ManifestChunk[] Chunks);

    public async Task<IReadOnlyDictionary<GamePath, GameFileRecord>> Read(GameInstallation installation, LocatorId[] locatorIds)
    {
        if (!Supports(installation.LocatorResult.Store)) return Empty;
        var path = GetSnapshotPath(installation);
        if (!File.Exists(path)) return Empty;

        try
        {
            var current = Locate(installation);
            if (current is null)
            {
                logger.LogWarning("Cannot verify installed Cyberpunk 2077 build. Ignoring the local game baseline.");
                return Empty;
            }

            var currentIds = GetIds(current.LocatorIds);
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var baseline = await JsonSerializer.DeserializeAsync<Snapshot>(stream);
            if (baseline is null || !MatchesBuild(baseline, currentIds) || !MatchesBuild(baseline, GetIds(locatorIds)))
            {
                logger.LogWarning("Local Cyberpunk 2077 baseline does not match the installed build or selected version. Run cyberpunk baseline refresh.");
                return Empty;
            }

            var files = new Dictionary<GamePath, GameFileRecord>();
            foreach (var archive in baseline.Archives)
            {
                if (archive is null || !TryGetArchivePath(archive.Path, out var gamePath))
                    throw new InvalidDataException("Invalid game archive path in baseline");

                files.Add(gamePath, new GameFileRecord
                {
                    Path = gamePath,
                    Size = Size.From(archive.Size),
                    Hash = Hash.From(archive.Hash),
                    // The local baseline only uses the verified full digest.
                    MinimalHash = Hash.Zero,
                });
            }

            return files;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            logger.LogWarning(exception, "Cannot read the local Cyberpunk 2077 baseline. Treating its files as unverified.");
            return Empty;
        }
    }

    public async Task<int> Refresh(GameInstallation installation, AbsolutePath? cleanSource, AbsolutePath? steamManifests, string? steamBranch, CancellationToken token)
    {
        var current = Locate(installation) ?? throw new InvalidOperationException("The selected Cyberpunk 2077 installation could not be located.");
        var ids = GetIds(current.LocatorIds);
        if (ids.Length == 0) throw new InvalidOperationException("The installed build has no store manifest identifiers.");

        var root = cleanSource ?? current.Path;
        if (!root.DirectoryExists()) throw new DirectoryNotFoundException(root.GetFullPath());
        var manifest = current.Store == GameStore.Steam
            ? await ReadSteamManifests(current, steamManifests, ids, steamBranch, token)
            : current.Store == GameStore.GOG
                ? await ReadGogManifests(current, token)
                : throw new InvalidOperationException("Local baseline refresh requires a detected Steam or GOG installation.");

        var archives = new List<VerifiedArchive>();
        foreach (var candidates in manifest.GroupBy(file => file.Path, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            var file = root / candidates.Key;
            if (!file.FileExists) continue;

            foreach (var candidate in candidates)
            {
                await using var stream = new FileStream(file.GetFullPath(), FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var result = await VerifyArchive(stream, candidate, token);
                if (result is null) continue;
                archives.Add(result);
                break;
            }
        }

        if (archives.Count == 0)
            throw new InvalidOperationException("No archives matched the installed store manifests. The existing baseline was kept.");

        var latest = Locate(installation);
        if (latest is null || !ids.SequenceEqual(GetIds(latest.LocatorIds), StringComparer.Ordinal))
            throw new InvalidOperationException("The store build changed during refresh. Wait for the game update and run refresh again.");

        var path = GetSnapshotPath(installation);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await JsonSerializer.SerializeAsync(stream, new Snapshot(FormatVersion, ids, archives.ToArray()), cancellationToken: token);

            token.ThrowIfCancellationRequested();
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }

        return archives.Count;
    }

    private static GameLocatorResult? Locate(GameInstallation installation)
    {
        var previous = installation.LocatorResult;
        return previous.Locator.Locate().FirstOrDefault(candidate => candidate.Game.GameId == previous.Game.GameId &&
            candidate.Store == previous.Store && candidate.Path == previous.Path &&
            candidate.StoreIdentifier == previous.StoreIdentifier);
    }

    private string GetSnapshotPath(GameInstallation installation)
    {
        var locator = installation.LocatorResult;
        var directory = fileSystem.OS.MatchPlatform(
            onWindows: () => KnownPath.LocalApplicationDataDirectory,
            onLinux: () => KnownPath.XDG_DATA_HOME,
            onOSX: () => KnownPath.LocalApplicationDataDirectory
        );
        var identity = $"{locator.Store.Value}\n{locator.StoreIdentifier}\n{locator.Path.GetFullPath()}";
        var fileName = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return (fileSystem.GetKnownPath(directory) / "NexusMods.App/Cyberpunk2077Baseline" / $"{fileName}.json").GetFullPath();
    }

    private static bool Supports(GameStore store) => store == GameStore.Steam || store == GameStore.GOG;

    private static string[] GetIds(IEnumerable<LocatorId> locatorIds)
        => locatorIds.Select(id => id.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    internal static bool MatchesBuild(Snapshot baseline, string[] locatorIds)
        => baseline.Format == FormatVersion && locatorIds.Length > 0 && baseline.LocatorIds is not null &&
           baseline.Archives is { Length: > 0 } && baseline.LocatorIds.SequenceEqual(locatorIds, StringComparer.Ordinal);

    internal static bool TryGetArchivePath(string path, out GamePath gamePath)
    {
        gamePath = default;
        if (string.IsNullOrEmpty(path) || path.Contains(':')) return false;
        var normalized = path.Replace('\\', '/');
        var parts = normalized.Split('/');
        if (parts.Length < 4 || parts.Any(part => part.Length == 0 || part is "." or "..")) return false;
        if (!normalized.StartsWith("archive/pc/content/", StringComparison.OrdinalIgnoreCase) &&
            !normalized.StartsWith("archive/pc/ep1/", StringComparison.OrdinalIgnoreCase)) return false;
        if (!normalized.EndsWith(".archive", StringComparison.OrdinalIgnoreCase)) return false;
        gamePath = new GamePath(LocationId.Game, normalized);
        return true;
    }

    private async Task<List<ManifestArchive>> ReadSteamManifests(GameLocatorResult current, AbsolutePath? suppliedCache, string[] ids, string? branch, CancellationToken token)
    {
        var steamApps = current.Path.Parent.Parent;
        var cacheDirectories = suppliedCache is { } cache
            ? new[] { cache }
            : new[] { steamApps.Parent / "depotcache", steamApps / "depotcache" };

        var archives = new List<ManifestArchive>();
        var missing = new HashSet<ManifestId>();
        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            if (!ulong.TryParse(id, out var expectedManifest)) continue;
            var found = false;
            foreach (var directory in cacheDirectories)
            {
                if (!directory.DirectoryExists()) continue;
                foreach (var manifestPath in directory.EnumerateFiles($"*_{id}.manifest", recursive: false))
                {
                    try
                    {
                        using var stream = manifestPath.Read();
                        var manifest = DepotManifest.Deserialize(stream);
                        if (manifest.ManifestGID != expectedManifest || manifest.FilenamesEncrypted || manifest.Files is null ||
                            !string.Equals(manifestPath.FileName.ToString(), $"{manifest.DepotID}_{id}.manifest", StringComparison.OrdinalIgnoreCase)) continue;
                        foreach (var file in manifest.Files)
                        {
                            if (!TryGetArchivePath(file.FileName, out var path) || file.FileHash is not { Length: 20 }) continue;
                            archives.Add(new ManifestArchive(path.Path.Path, HashAlgorithmName.SHA1, [new ManifestChunk(file.TotalSize, file.FileHash)]));
                        }
                        found = true;
                        break;
                    }
                    catch (Exception exception) when (exception is IOException or InvalidDataException)
                    {
                        logger.LogWarning(exception, "Could not read Steam depot manifest {Path}", manifestPath);
                    }
                }
                if (found) break;
            }

            if (!found) missing.Add(ManifestId.From(expectedManifest));
        }

        if (missing.Count > 0 && !string.IsNullOrWhiteSpace(branch))
            await AddSteamCdnManifests(archives, missing, branch, token);

        foreach (var id in missing)
            logger.LogWarning("Steam depot manifest {ManifestId} is unavailable or encrypted. Its archives are still unverified.", id);

        return archives;
    }

    private async Task AddSteamCdnManifests(List<ManifestArchive> archives, HashSet<ManifestId> missing, string branch, CancellationToken token)
    {
        var steam = services.GetRequiredService<ISteamSession>();
        await steam.Connect(token);
        // Steam publishes DLC depots through the base game and its DLC product.
        foreach (var appId in new[] { AppId.From(1091500u), AppId.From(2138330u) })
        {
            if (missing.Count == 0) break;
            var product = await steam.GetProductInfoAsync(appId, token);
            foreach (var depot in product.Depots)
            {
                if (!depot.Manifests.TryGetValue(branch, out var info) || !missing.Contains(info.ManifestId)) continue;
                var manifest = await steam.GetManifestContents(appId, depot.DepotId, info.ManifestId, branch, token);
                if (manifest.ManifestId != info.ManifestId || manifest.DepotId != depot.DepotId)
                    throw new InvalidDataException("Steam returned a different depot manifest.");

                foreach (var file in manifest.Files)
                {
                    if (!TryGetArchivePath(file.Path.Path, out var path)) continue;
                    archives.Add(new ManifestArchive(path.Path.Path, HashAlgorithmName.SHA1,
                        [new ManifestChunk(file.Size.Value, file.Hash.AsSpan().ToArray())]));
                }
                missing.Remove(info.ManifestId);
            }
        }
    }

    private async Task<List<ManifestArchive>> ReadGogManifests(GameLocatorResult current, CancellationToken token)
    {
        var client = services.GetRequiredService<GogClient>();
        // The GOG locator puts the build ID first, followed by installed DLC product IDs.
        if (!ulong.TryParse(current.StoreIdentifier, out var baseProductId) ||
            !ulong.TryParse(current.LocatorIds[0].Value, out var buildId) || buildId == 0)
            throw new InvalidOperationException("GOG does not advertise an installed Cyberpunk 2077 build ID.");

        // The Cyberpunk package ID can be returned by GOG detection, but only the game has builds.
        var productId = ProductId.From(baseProductId == 2093619782 ? 1423049311ul : baseProductId);
        var builds = await client.GetBuilds(productId, OS.windows, token, publicOnly: true);
        var build = builds.FirstOrDefault(candidate => candidate.BuildId.Value == buildId && candidate.Link is not null)
            ?? throw new InvalidOperationException($"Installed GOG build {buildId} is unavailable from the public GOG service.");
        var details = await client.GetBuildDetails(build, token);
        if (details.BuildId != build.BuildId || details.BaseProductId != productId)
            throw new InvalidDataException("GOG returned metadata for a different game build.");

        var installedProducts = new HashSet<ProductId> { productId };
        foreach (var id in current.LocatorIds.Skip(1))
        {
            if (ulong.TryParse(id.Value, out var dlcId)) installedProducts.Add(ProductId.From(dlcId));
        }

        var archives = new List<ManifestArchive>();
        foreach (var depot in details.Depots
                     .Where(depot => installedProducts.Contains(depot.ProductId) && (depot.OSBitness.Length == 0 || depot.OSBitness.Contains(64)))
                     .DistinctBy(depot => depot.Manifest))
        {
            var manifest = await client.GetDepot(depot, token);
            foreach (var file in manifest.Items)
            {
                if (!TryGetArchivePath(file.Path.Path, out var path) || file.Chunks.Length == 0) continue;
                var chunks = file.Md5 is { } fullDigest
                    ? new[] { new ManifestChunk(file.Chunks.Aggregate(0ul, (size, chunk) => checked(size + chunk.Size.Value)), fullDigest.AsSpan().ToArray()) }
                    : file.Chunks.Select(chunk => new ManifestChunk(chunk.Size.Value, chunk.Md5.AsSpan().ToArray())).ToArray();
                archives.Add(new ManifestArchive(path.Path.Path, HashAlgorithmName.MD5, chunks));
            }
        }
        return archives;
    }

    internal static async Task<VerifiedArchive?> VerifyArchive(Stream stream, ManifestArchive expected, CancellationToken token)
    {
        var size = expected.Chunks.Aggregate(0ul, (total, chunk) => checked(total + chunk.Size));
        if (size == 0 || (ulong)stream.Length != size) return null;

        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            using var storeDigest = IncrementalHash.CreateHash(expected.Algorithm);
            var contentDigest = new XxHash3();
            foreach (var chunk in expected.Chunks)
            {
                var remaining = chunk.Size;
                while (remaining > 0)
                {
                    var count = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, (ulong)buffer.Length)), token);
                    if (count == 0) return null;
                    storeDigest.AppendData(buffer, 0, count);
                    contentDigest.Append(buffer.AsSpan(0, count));
                    remaining -= (ulong)count;
                }
                if (!storeDigest.GetHashAndReset().AsSpan().SequenceEqual(chunk.Digest)) return null;
            }

            if ((ulong)stream.Length != size) return null;
            return new VerifiedArchive(expected.Path, size, contentDigest.GetCurrentHashAsUInt64());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
