using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DestinyLauncher.Models;

namespace DestinyLauncher.Services;

/// <summary>
/// Downloads large data packages (the baked map of each world) listed in the modpack manifest's optional
/// <c>dataPackages</c>. Each package is described by a channel index in a public repository
/// (<c>raw.githubusercontent.com/&lt;repo&gt;/main/channels/&lt;channel&gt;.json</c>) whose lots are release assets of that
/// repository. Lots land in <c>&lt;game directory&gt;/destinydynasty/mappack/&lt;id&gt;/</c> (the one game directory every edition
/// shares, so there is a single copy) exactly as published (nothing is unpacked);
/// <c>indice.json</c> is the channel index byte for byte and is written last, so the game never sees an index that points
/// at a lot that is missing.
/// <para>Update order: every new or changed lot is downloaded to <c>&lt;name&gt;.part</c> and verified (size and SHA-256);
/// only when all of them are good are they moved over their final names (atomic replace), stale lots are deleted and
/// the index is replaced. A failure leaves the previous index and lots in place.</para>
/// </summary>
public sealed class DataPackageService
{
    public const string PackagesFolder = "destinydynasty/mappack";
    public const string IndexFileName = "indice.json";
    private const string PartSuffix = ".part";
    private const string AsideSuffix = ".old";
    private const int MaxIndexBytes = 2097152;
    private const int Attempts = 3;

    private sealed record ChannelCache(string? ETag, string Body);

    private readonly LauncherPaths _paths;
    private readonly AppLogger _log;
    private readonly HttpClient _http;
    private readonly Func<int, TimeSpan> _retryDelay;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public DataPackageService(LauncherPaths paths, AppLogger log, HttpClient? httpClient = null, Func<int, TimeSpan>? retryDelay = null)
    {
        _paths = paths;
        _log = log;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        _retryDelay = retryDelay ?? (attempt => TimeSpan.FromSeconds(2 * attempt));
    }

    /// <summary>The folder of one package inside a game directory.</summary>
    public static string PackageDirectory(string instance, string id) =>
        Path.Combine(instance, PackagesFolder.Replace('/', Path.DirectorySeparatorChar), id);

    /// <summary>Bytes the installed packages of a game directory take on disk (0 if none).</summary>
    public static long InstalledBytes(string instance)
    {
        var root = Path.Combine(instance, PackagesFolder.Replace('/', Path.DirectorySeparatorChar));
        try
        {
            return Directory.Exists(root) ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    internal static void ValidateReference(DataPackageReference reference)
    {
        if (!Regex.IsMatch(reference.Id ?? "", "^[a-z0-9][a-z0-9_-]{0,63}$")
            || !Regex.IsMatch(reference.Repository ?? "", @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")
            || (reference.Repository ?? "").Split('/').Any(x => x is "." or "..")
            || !Regex.IsMatch(reference.Channel ?? "", "^[a-z0-9][a-z0-9_-]{0,63}$"))
            throw new InvalidDataException($"Paquete de datos inválido en el manifiesto: «{reference.Id}».");
    }

    internal static DataPackageIndex ParseIndex(byte[] body, DataPackageReference reference)
    {
        DataPackageIndex? index;
        try { index = JsonSerializer.Deserialize<DataPackageIndex>(body, Json); }
        catch (JsonException ex) { throw new InvalidDataException($"El índice de «{reference.Id}» no es JSON válido.", ex); }
        if (index is null) throw new InvalidDataException($"El índice de «{reference.Id}» está vacío.");
        if (index.SchemaVersion != 1) throw new InvalidDataException($"Versión de índice no compatible en «{reference.Id}»: {index.SchemaVersion}.");
        if (!string.Equals(index.Id, reference.Id, StringComparison.Ordinal)) throw new InvalidDataException($"El índice pertenece a otro paquete («{index.Id}»).");
        if (string.IsNullOrWhiteSpace(index.Version) || index.Version.Length > 64) throw new InvalidDataException($"El índice de «{reference.Id}» no tiene una versión válida.");
        if (index.Lots is null) throw new InvalidDataException($"El índice de «{reference.Id}» no tiene lista de lotes.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lot in index.Lots)
        {
            if (lot is null || !Regex.IsMatch(lot.Name ?? "", "^[A-Za-z0-9._-]{1,128}$") || lot.Name!.Contains("..")
                || !lot.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Nombre de lote no permitido en «{reference.Id}»: «{lot?.Name}».");
            if (!names.Add(lot.Name)) throw new InvalidDataException($"El índice de «{reference.Id}» repite el lote «{lot.Name}».");
            if (lot.Size <= 0 || !Regex.IsMatch(lot.Sha256 ?? "", "^[a-fA-F0-9]{64}$"))
                throw new InvalidDataException($"Tamaño o SHA-256 incorrecto para el lote «{lot.Name}».");
            if (!Uri.TryCreate(lot.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com"
                || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0
                || !Regex.IsMatch(uri.AbsolutePath, "^/" + Regex.Escape(reference.Repository) + "/releases/download/[^/]+/[^/]+$", RegexOptions.IgnoreCase))
                throw new InvalidDataException($"El lote «{lot.Name}» no se descarga de las releases de {reference.Repository}.");
        }
        return index;
    }

    /// <summary>
    /// Brings every package of <paramref name="packages"/> up to date inside the shared game directory. Packages whose
    /// channel cannot be read (offline, GitHub down) keep what is installed. Throws on the first package that fails
    /// to update (bad index, bad download after retries, a lot that cannot be replaced, Minecraft running on that
    /// directory); what was installed stays usable.
    /// </summary>
    public async Task<DataPackageSyncResult> SyncAsync(IReadOnlyList<DataPackageReference> packages,
        IProgress<(string status, double value)>? progress, CancellationToken token)
    {
        var instance = _paths.GameDirectory;
        var result = new DataPackageSyncResult();
        foreach (var reference in packages)
        {
            ValidateReference(reference);
            progress?.Report(("Comprobando el mapa", 0));
            var body = await ReadChannelAsync(reference, token);
            if (body is null) { result.Skipped.Add(reference.Id); continue; }
            var index = ParseIndex(body, reference);
            var downloaded = await ApplyAsync(instance, reference, index, body, progress, token);
            result.Updated.Add((reference.Id, index.Version, downloaded));
        }
        return result;
    }

    private async Task<long> ApplyAsync(string instance, DataPackageReference reference, DataPackageIndex index, byte[] body,
        IProgress<(string status, double value)>? progress, CancellationToken token)
    {
        // Like the pack files: never while a Minecraft is using the shared directory (the game reads these lots).
        using var gameLock = SharedGameDirectoryLock.Acquire(_paths, "Minecraft está usando la carpeta compartida. Cierra el juego antes de actualizar el mapa.");
        var directory = PackageDirectory(instance, reference.Id);
        var root = Path.GetFullPath(instance);
        if (!Path.GetFullPath(directory).StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("El paquete de datos sale del directorio de la instancia.");
        InstallationDataService.RejectLinks(directory);
        Directory.CreateDirectory(directory);
        var indexPath = Path.Combine(directory, IndexFileName);

        // What is already verified: the index on disk was written only after all of its lots were good.
        var installed = ReadInstalledIndex(indexPath, reference);
        var pending = new List<DataPackageLot>();
        foreach (var lot in index.Lots)
        {
            token.ThrowIfCancellationRequested();
            var target = Path.Combine(directory, lot.Name);
            InstallationDataService.RejectLinks(target);
            if (File.Exists(target) && new FileInfo(target).Length == lot.Size)
            {
                if (installed.TryGetValue(lot.Name, out var known) && known.Size == lot.Size && known.Sha256.Equals(lot.Sha256, StringComparison.OrdinalIgnoreCase))
                    continue;
                // A lot the installed index does not vouch for (an interrupted run): trust it only after hashing.
                if (await HashFileAsync(target, token) is var hash && hash.Equals(lot.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
            }
            pending.Add(lot);
        }

        long total = pending.Sum(l => l.Size), done = 0;
        var verified = new List<string>();
        try
        {
            foreach (var lot in pending)
            {
                var part = Path.Combine(directory, lot.Name + PartSuffix);
                InstallationDataService.RejectLinks(part);
                await LaunchControl.CheckpointAsync(progress, token);
                if (!File.Exists(part) || new FileInfo(part).Length != lot.Size ||
                    !(await HashFileAsync(part, token)).Equals(lot.Sha256, StringComparison.OrdinalIgnoreCase))
                    await DownloadLotAsync(directory, lot, done, total, progress, token);
                verified.Add(part);
                done += lot.Size;
            }
            await LaunchControl.CheckpointAsync(progress, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (done > 0 && (progress is not LaunchControl control || !await control.KeepAsync(done)))
                foreach (var part in verified) TryDelete(part);
            throw;
        }

        // Every lot is verified: now replace them, drop the ones that left the index, and only then the index itself.
        foreach (var lot in pending)
            Replace(Path.Combine(directory, lot.Name + PartSuffix), Path.Combine(directory, lot.Name));
        var keep = index.Lots.Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            var name = Path.GetFileName(file);
            var stale = name.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase) || name.EndsWith(AsideSuffix, StringComparison.OrdinalIgnoreCase)
                || (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !keep.Contains(name));
            if (!stale) continue;
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log.Info($"Could not delete stale map lot {name}: {ex.Message}"); }
        }
        var indexPart = indexPath + PartSuffix;
        // Once replacement starts, finish the index even if the next stage was canceled.
        await File.WriteAllBytesAsync(indexPart, body, CancellationToken.None);
        File.Move(indexPart, indexPath, true);
        progress?.Report(($"Mapa actualizado · {index.Version}", 1));
        _log.Info($"Data package {reference.Id} {index.Version}: downloaded {pending.Count} lot(s), {total} bytes.");
        return total;
    }

    private async Task DownloadLotAsync(string directory, DataPackageLot lot, long done, long total,
        IProgress<(string status, double value)>? progress, CancellationToken token)
    {
        var part = Path.Combine(directory, lot.Name + PartSuffix);
        InstallationDataService.RejectLinks(part);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await LaunchControl.CheckpointAsync(progress, token);
                using var response = await _http.GetAsync(new Uri(lot.Url), HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long length && length != lot.Size)
                    throw new InvalidDataException($"El tamaño anunciado del lote «{lot.Name}» no coincide con el índice.");
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long received = 0;
                await using (var input = await response.Content.ReadAsStreamAsync(token))
                await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true))
                {
                    var buffer = new byte[131072];
                    var lastProgress = Environment.TickCount64;
                    int count;
                    while ((count = await input.ReadAsync(buffer, token)) > 0)
                    {
                        await LaunchControl.CheckpointAsync(progress, token);
                        received += count;
                        if (received > lot.Size) throw new InvalidDataException($"La descarga del lote «{lot.Name}» supera su tamaño.");
                        hasher.AppendData(buffer, 0, count);
                        await output.WriteAsync(buffer.AsMemory(0, count), token);
                        if (Environment.TickCount64 - lastProgress >= 120)
                        {
                            Report(progress, done + received, total);
                            lastProgress = Environment.TickCount64;
                        }
                    }
                }
                var hash = Convert.ToHexString(hasher.GetHashAndReset());
                if (received != lot.Size || !hash.Equals(lot.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"No coincide el tamaño o SHA-256 del lote «{lot.Name}».");
                Report(progress, done + lot.Size, total);
                return;
            }
            catch (Exception ex) when (attempt < Attempts && !token.IsCancellationRequested
                && ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
            {
                _log.Info($"Map lot {lot.Name} failed (attempt {attempt}/{Attempts}): {ex.Message}");
                TryDelete(part);
                await Task.Delay(_retryDelay(attempt), token);
            }
            catch
            {
                TryDelete(part);
                throw;
            }
        }
    }

    /// <summary>
    /// Puts a verified lot over its final name. Normally one atomic replace; but Windows refuses to replace a file that is
    /// open, even when it was opened sharing delete (as the game opens lots). Then the old lot is renamed aside first (allowed
    /// with that sharing), the new one moved in, and the old one deleted (it goes away when the game closes it). If the game
    /// holds it without sharing delete, the rename fails too and the update fails, leaving the previous index.
    /// </summary>
    private static void Replace(string part, string target)
    {
        try
        {
            File.Move(part, target, true);
        }
        catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(target))
        {
            var aside = target + AsideSuffix;
            TryDelete(aside);
            File.Move(target, aside);
            File.Move(part, target);
            TryDelete(aside);
        }
    }

    private static void Report(IProgress<(string status, double value)>? progress, long received, long total) =>
        progress?.Report(($"Descargando mapa · {received}/{total} bytes", total > 0 ? (double)received / total : 1));

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static Dictionary<string, DataPackageLot> ReadInstalledIndex(string path, DataPackageReference reference)
    {
        try
        {
            if (!File.Exists(path)) return new(StringComparer.OrdinalIgnoreCase);
            return ParseIndex(File.ReadAllBytes(path), reference).Lots.ToDictionary(l => l.Name, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
    }

    /// <summary>
    /// The channel index, as published (raw bytes), or null if it cannot be read now (offline, timeout, GitHub
    /// error): the caller keeps what is installed. Same ETag cache and fresh-URL revalidation as the floating mods.
    /// </summary>
    private async Task<byte[]?> ReadChannelAsync(DataPackageReference reference, CancellationToken token)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reference.Repository.ToLowerInvariant() + "\n" + reference.Channel)));
        var cachePath = Path.Combine(_paths.Cache, "data-packages", key + ".json");
        ChannelCache? cached = null;
        try { cached = JsonSerializer.Deserialize<ChannelCache>(await File.ReadAllTextAsync(cachePath, token)); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var endpoint = $"https://raw.githubusercontent.com/{reference.Repository}/main/channels/{reference.Channel}.json?check={Guid.NewGuid():N}";
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            request.Headers.UserAgent.ParseAdd("DestinyLauncher");
            if (cached?.ETag is string tag && EntityTagHeaderValue.TryParse(tag, out var etag)) request.Headers.IfNoneMatch.Add(etag);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotModified && cached is not null) return Convert.FromBase64String(cached.Body);
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var bytes = new byte[81920]; int read;
            while ((read = await source.ReadAsync(bytes, timeout.Token)) > 0)
            {
                if (buffer.Length + read > MaxIndexBytes) throw new InvalidDataException($"El índice de «{reference.Id}» es demasiado grande.");
                buffer.Write(bytes, 0, read);
            }
            var body = buffer.ToArray();
            var temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                InstallationDataService.RejectLinks(cachePath);
                Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new ChannelCache(response.Headers.ETag?.ToString(), Convert.ToBase64String(body))), token);
                File.Move(temporary, cachePath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log.Info("Could not cache data package channel: " + ex.Message); }
            finally { TryDelete(temporary); }
            return body;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _log.Info($"Data package channel unavailable for {reference.Id}; keeping the installed copy. {ex.Message}");
            return null;
        }
    }
}

public sealed class DataPackageSyncResult
{
    /// <summary>Packages brought up to date: id, index version and bytes downloaded (0 if nothing changed).</summary>
    public List<(string Id, string Version, long Downloaded)> Updated { get; } = [];
    /// <summary>Packages whose channel could not be read now; their installed copy is kept.</summary>
    public List<string> Skipped { get; } = [];
}
