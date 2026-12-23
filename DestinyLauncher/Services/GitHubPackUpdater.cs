using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DestinyLauncher.Models;

namespace DestinyLauncher.Services;

/// <summary>
/// Pulls a small JSON manifest (for example from GitHub Raw) and only downloads
/// changed files. File URLs can point at individual GitHub Release assets.
/// </summary>
public sealed class GitHubPackUpdater
{
    private static readonly HttpClient DefaultClient = new() { Timeout = TimeSpan.FromMinutes(5) };
    private const string StateFileName = ".destiny-managed-files.json";
    private static readonly HashSet<string> ManagedRoots = new(FileSystemPathPolicy.Comparer)
    {
        "mods", "config", "defaultconfigs", "resourcepacks", "shaderpacks", "kubejs", "scripts"
    };
    private static readonly HashSet<string> ProtectedRoots = new(FileSystemPathPolicy.Comparer)
    {
        "saves", "screenshots", "logs", "crash-reports", "assets", "libraries", "versions",
        "natives", "resource-cache", "webcache", "shader-cache", "server-resource-packs"
    };
    private static readonly HashSet<string> ProtectedFiles = new(FileSystemPathPolicy.Comparer)
    {
        "options.txt", "optionsof.txt", "servers.dat", "servers.dat_old", "launcher_profiles.json",
        "usercache.json", "usernamecache.json", "launcher_accounts.json", StateFileName,
        "destiny-installed.json", "latest.log"
    };

    private readonly LauncherPaths _paths;
    private readonly AppLogger _log;
    private readonly HttpClient _http;
    private readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    public GitHubPackUpdater(LauncherPaths paths, AppLogger log, HttpClient? httpClient = null)
    {
        _paths = paths;
        _log = log;
        _http = httpClient ?? DefaultClient;
    }

    public async Task<PackUpdateCheck> CheckAsync(PackDefinition pack, IProgress<(string status, double value)>? progress, CancellationToken token)
        => await PlanUpdateAsync(pack, await ReadManifestAsync(pack, token), progress, token);

    // Startup reads remote version metadata only. Never opens, hashes or enumerates the pack.
    public async Task<PackManifest> ReadManifestAsync(PackDefinition pack, CancellationToken token)
    {
        if (!Uri.TryCreate(pack.ManifestUrl, UriKind.Absolute, out var manifestUri) || manifestUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Configura una URL HTTPS válida para el manifiesto del modpack.");

        using var request = new HttpRequestMessage(HttpMethod.Get, manifestUri);
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var responseStream = await response.Content.ReadAsStreamAsync(token);
        var manifest = await JsonSerializer.DeserializeAsync<PackManifest>(responseStream, _json, token)
            ?? throw new InvalidDataException("El manifiesto del modpack está vacío o no es JSON válido.");
        ValidateManifest(pack, manifest);
        return manifest;
    }

    public async Task<PackUpdateCheck> PlanUpdateAsync(PackDefinition pack, PackManifest manifest,
        IProgress<(string status, double value)>? progress, CancellationToken token)
    {
        ValidateManifest(pack, manifest);
        var state = ReadState(Path.Combine(_paths.Instance(pack.Slug), StateFileName), pack.Slug);
        var resolved = await new GitHubModResolver(_paths, _log, _http).ResolveAsync(manifest, state?.Files ?? [], progress, token);
        return await PlanUpdateCoreAsync(pack, resolved, progress, token, floatingOnly: false);
    }

    public async Task<PackUpdateCheck> PrepareForPlayAsync(PackDefinition pack, PackManifest manifest, string installedVersion,
        IProgress<(string status, double value)>? progress, CancellationToken token)
    {
        ValidateManifest(pack, manifest);
        var state = ReadState(Path.Combine(_paths.Instance(pack.Slug), StateFileName), pack.Slug);
        var sameVersion = installedVersion == manifest.Version && state is not null && state.Version == manifest.Version;
        if (sameVersion && !manifest.Files.Any(GitHubModResolver.IsLatest)) return new PackUpdateCheck(manifest, [], [], []);
        var resolved = await new GitHubModResolver(_paths, _log, _http).ResolveAsync(manifest, state?.Files ?? [], progress, token);
        return await PlanUpdateCoreAsync(pack, resolved, progress, token, floatingOnly: sameVersion);
    }

    private async Task<PackUpdateCheck> PlanUpdateCoreAsync(PackDefinition pack, PackManifest manifest,
        IProgress<(string status, double value)>? progress, CancellationToken token, bool floatingOnly)
    {
        ValidateManifest(pack, manifest);
        await GameProfileSession.SeedProfileConfigAsync(_paths, pack.Slug, token);
        var statePath = Path.Combine(_paths.Instance(pack.Slug), StateFileName);
        var local = ReadState(statePath, pack.Slug);
        var localFiles = local?.Files.ToDictionary(x => NormalizePath(x.Path), FileSystemPathPolicy.Comparer)
                         ?? new Dictionary<string, ManagedPackFile>(FileSystemPathPolicy.Comparer);
        var overrides = (local?.Overrides ?? []).ToHashSet(FileSystemPathPolicy.Comparer);
        var preservedOverrides = new HashSet<string>(floatingOnly ? overrides : [], FileSystemPathPolicy.Comparer);
        var changed = new List<PackManifestFile>();
        var completed = 0;
        var candidateCount = manifest.Files.Count(file => !localFiles.TryGetValue(NormalizePath(file.Path), out var baseline) ||
            baseline.Size != file.Size || !baseline.Sha256.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase));
        foreach (var file in manifest.Files)
        {
            token.ThrowIfCancellationRequested();
            var normalized = NormalizePath(file.Path);
            if (floatingOnly && !GitHubModResolver.IsLatest(file))
            {
                if (overrides.Contains(normalized)) preservedOverrides.Add(normalized);
                continue;
            }
            // Only upstream changes need inspection. An unchanged upstream entry is not a
            // reason to repair, hash or reinstall a player's edited/deleted local file.
            if (localFiles.TryGetValue(normalized, out var baseline) && baseline.Size == file.Size &&
                baseline.Sha256.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                if (overrides.Contains(normalized)) preservedOverrides.Add(normalized);
                continue;
            }
            var target = PackTargetPath(pack.Slug, normalized);
            if (localFiles.ContainsKey(normalized) && !File.Exists(target))
            {
                preservedOverrides.Add(normalized); // A player's intentional deletion.
                completed++;
                progress?.Report(($"Comprobando archivos · {completed}/{candidateCount}", .02 + .38 * completed / Math.Max(1, candidateCount)));
                continue;
            }
            var isCurrent = false;
            string? localHash = null;
            if (File.Exists(target))
            {
                var info = new FileInfo(target);
                localHash = await HashFileAsync(target, token);
                isCurrent = info.Length == file.Size && localHash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase);
            }
            if ((!localFiles.ContainsKey(normalized) || overrides.Contains(normalized)) && File.Exists(target) && !isCurrent)
            {
                preservedOverrides.Add(normalized);
            }
            else if (localFiles.TryGetValue(normalized, out var previouslyManaged) && File.Exists(target) &&
                     !string.IsNullOrEmpty(localHash) && !localHash.Equals(previouslyManaged.Sha256, StringComparison.OrdinalIgnoreCase) && !isCurrent)
            {
                overrides.Add(normalized);
                preservedOverrides.Add(normalized);
            }
            else
            {
                overrides.Remove(normalized);
                if (!isCurrent) changed.Add(file);
            }
            completed++;
            progress?.Report(($"Comprobando archivos · {completed}/{candidateCount}", .02 + .38 * completed / Math.Max(1, candidateCount)));
        }

        var desired = manifest.Files.Select(x => NormalizePath(x.Path)).ToHashSet(FileSystemPathPolicy.Comparer);
        var removed = new List<string>();
        foreach (var (path, tracked) in localFiles.Where(x => !desired.Contains(x.Key)))
        {
            if (floatingOnly) continue;
            var target = PackTargetPath(pack.Slug, path);
            if (!File.Exists(target)) continue;
            var localHash = await HashFileAsync(target, token);
            if (overrides.Contains(path) || !localHash.Equals(tracked.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                overrides.Add(path);
                preservedOverrides.Add(path);
            }
            else removed.Add(path);
        }
        _log.Info($"Manifest checked: {pack.Slug} {manifest.Version}; changed={changed.Count}, removed={removed.Count}, preserved={preservedOverrides.Count}");
        return new PackUpdateCheck(manifest, changed, removed, preservedOverrides.ToArray(), floatingOnly);
    }

    // Explicit repair restores official content even when it was edited/deleted locally.
    // Normal launches and incremental updates never select this policy.
    public async Task<PackUpdateCheck> RepairAsync(PackDefinition pack, PackManifest manifest, bool removeThirdPartyMods,
        IProgress<(string status, double value)>? progress, CancellationToken token)
    {
        ValidateManifest(pack, manifest);
        await GameProfileSession.SeedProfileConfigAsync(_paths, pack.Slug, token);
        var installed = ReadState(Path.Combine(_paths.Instance(pack.Slug), StateFileName), pack.Slug);
        manifest = await new GitHubModResolver(_paths, _log, _http).ResolveAsync(manifest, installed?.Files ?? [], progress, token);
        if (manifest.Files.Count == 0 || (removeThirdPartyMods && !manifest.Files.Any(f => NormalizePath(f.Path).StartsWith("mods/", FileSystemPathPolicy.Comparison))))
            throw new InvalidDataException("El manifiesto no contiene archivos oficiales suficientes para reparar el modpack.");
        var instance = _paths.Instance(pack.Slug);
        var changed = new List<PackManifestFile>();
        var desired = manifest.Files.Select(f => NormalizePath(f.Path)).ToHashSet(FileSystemPathPolicy.Comparer);
        var removed = new HashSet<string>(FileSystemPathPolicy.Comparer);
        var preserved = new HashSet<string>(FileSystemPathPolicy.Comparer);
        var completed = 0;
        foreach (var file in manifest.Files)
        {
            token.ThrowIfCancellationRequested();
            var target = PackTargetPath(pack.Slug, file.Path, repair: true);
            if (!File.Exists(target) || new FileInfo(target).Length != file.Size ||
                !(await HashFileAsync(target, token)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) changed.Add(file);
            progress?.Report(($"Comprobando archivos · {++completed}/{manifest.Files.Count}", .02 + .38 * completed / manifest.Files.Count));
        }
        var oldState = ReadState(RepairTargetPath(instance, StateFileName, metadata: true), pack.Slug);
        foreach (var file in oldState?.Files ?? [])
        {
            token.ThrowIfCancellationRequested();
            var relative = NormalizePath(file.Path);
            if (desired.Contains(relative)) continue;
            var target = PackTargetPath(pack.Slug, relative, repair: true);
            if (!File.Exists(target)) continue;
            if ((await HashFileAsync(target, token)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) removed.Add(relative);
            else preserved.Add(relative);
        }
        if (removeThirdPartyMods)
        {
            var mods = RepairTargetPath(instance, "mods/.repair-scan");
            mods = Path.GetDirectoryName(mods)!;
            if (Directory.Exists(mods))
                foreach (var file in Directory.EnumerateFiles(mods, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint }))
                {
                    token.ThrowIfCancellationRequested();
                    var relative = NormalizePath(Path.GetRelativePath(instance, file));
                    _ = RepairTargetPath(instance, relative);
                    if (!desired.Contains(relative)) { removed.Add(relative); preserved.Remove(relative); }
                }
        }
        var repair = new PackUpdateCheck(manifest, changed, removed.ToArray(), preserved.ToArray());
        await ApplyCoreAsync(pack, repair, progress, token, repair: true);
        return repair;
    }

    public Task ApplyAsync(PackDefinition pack, PackUpdateCheck update, IProgress<(string status, double value)>? progress, CancellationToken token)
        => ApplyCoreAsync(pack, update, progress, token, repair: false);

    private async Task ApplyCoreAsync(PackDefinition pack, PackUpdateCheck update, IProgress<(string status, double value)>? progress, CancellationToken token, bool repair)
    {
        ValidateManifest(pack, update.Manifest);
        using var gameLock = SharedGameDirectoryLock.Acquire(_paths, "Minecraft está usando la carpeta compartida. Cierra el juego antes de actualizar los archivos del perfil.");
        await GameProfileSession.SeedProfileConfigAsync(_paths, pack.Slug, token);
        var instance = _paths.Instance(pack.Slug);
        string Target(string relative)
        {
            var target = PackTargetPath(pack.Slug, relative, repair);
            InstallationDataService.RejectLinks(target);
            return target;
        }
        if (repair)
        {
            _ = RepairTargetPath(instance, StateFileName, metadata: true);
            _ = RepairTargetPath(instance, StateFileName + ".next", metadata: true);
            _ = RepairTargetPath(instance, "destiny-installed.json", metadata: true);
        }
        Directory.CreateDirectory(instance);
        var requiredDownloadBytes = update.ChangedFiles.Sum(file => file.Size);
        var requiredBackupBytes = update.ChangedFiles.Select(file => file.Path).Concat(update.RemovedFiles)
            .Distinct(FileSystemPathPolicy.Comparer).Select(Target).Where(File.Exists).Sum(path => new FileInfo(path).Length);
        StorageSpaceGuard.RequireBytes(_paths.Temp, checked(requiredDownloadBytes + requiredBackupBytes));
        StorageSpaceGuard.RequireBytes(instance, requiredDownloadBytes);
        var workspace = Path.Combine(_paths.Temp, $"manifest-{pack.Slug}-{Guid.NewGuid():N}");
        var downloads = Path.Combine(workspace, "downloads");
        var backups = Path.Combine(workspace, "backups");
        Directory.CreateDirectory(downloads);
        Directory.CreateDirectory(backups);
        var oldStatePath = Path.Combine(instance, StateFileName);
        InstallationDataService.RejectLinks(oldStatePath);
        InstallationDataService.RejectLinks(oldStatePath + ".next");
        var oldState = ReadState(oldStatePath, pack.Slug);
        var oldManaged = (oldState?.Files ?? []).Select(x => NormalizePath(x.Path)).ToHashSet(FileSystemPathPolicy.Comparer);
        var keepBackups = false;
        var verified = new List<(string staged, string cache, long size)>();
        var cacheDirectory = Path.Combine(_paths.Temp, "verified-mods");

        try
        {
            var downloadNumber = 0;
            long downloadedBytes = 0;
            var totalDownloadBytes = update.ChangedFiles.Sum(file => file.Size);
            var downloadLabel = update.FloatingOnly ? "Descargando mods" : "Descargando modpack";
            // One buffer for the transaction, below the large-object heap threshold.
            var buffer = update.ChangedFiles.Count > 0 ? new byte[64 * 1024] : [];
            foreach (var file in update.ChangedFiles)
            {
                token.ThrowIfCancellationRequested();
                await LaunchControl.CheckpointAsync(progress, token);
                ValidateFile(file);
                progress?.Report(($"{downloadLabel} · {downloadedBytes}/{totalDownloadBytes} bytes", .4 + .48 * downloadNumber / Math.Max(1, update.ChangedFiles.Count)));
                var target = Target(NormalizePath(file.Path));
                if (!repair && File.Exists(target) && !oldManaged.Contains(NormalizePath(file.Path)))
                    throw new IOException($"El archivo «{file.Path}» ya existe y no pertenece al launcher. Se conservó sin cambios.");

                var staged = SafeTargetPath(downloads, NormalizePath(file.Path));
                Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                var cache = Path.Combine(cacheDirectory, file.Sha256.ToLowerInvariant());
                if (File.Exists(cache))
                {
                    InstallationDataService.RejectLinks(cache);
                    if (new FileInfo(cache).Length == file.Size && (await HashFileAsync(cache, token)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Move(cache, staged);
                        verified.Add((staged, cache, file.Size));
                        downloadedBytes += file.Size;
                        downloadNumber++;
                        continue;
                    }
                    File.Delete(cache);
                }
                using var response = await _http.GetAsync(new Uri(file.Url), HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long contentLength && contentLength != file.Size)
                    throw new InvalidDataException($"El tamaño anunciado para «{file.Path}» no coincide con el manifiesto.");

                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var input = await response.Content.ReadAsStreamAsync(token))
                await using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, true))
                {
                    long received = 0;
                    var lastProgress = Environment.TickCount64;
                    int count;
                    while ((count = await input.ReadAsync(buffer, token)) > 0)
                    {
                        await LaunchControl.CheckpointAsync(progress, token);
                        received += count;
                        if (received > file.Size)
                            throw new InvalidDataException($"La descarga de «{file.Path}» supera el tamaño declarado en el manifiesto.");
                        hasher.AppendData(buffer, 0, count);
                        await output.WriteAsync(buffer.AsMemory(0, count), token);
                        if (Environment.TickCount64 - lastProgress >= 120)
                        {
                            progress?.Report(($"{downloadLabel} · {downloadedBytes + received}/{totalDownloadBytes} bytes", .4 + .48 * (downloadNumber + (file.Size > 0 ? (double)received / file.Size : 0)) / Math.Max(1, update.ChangedFiles.Count)));
                            lastProgress = Environment.TickCount64;
                        }
                    }

                    var actualHash = Convert.ToHexString(hasher.GetHashAndReset());
                    if (received != file.Size || !actualHash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"No coincide el tamaño o SHA-256 del archivo «{file.Path}».");
                }

                verified.Add((staged, cache, file.Size));
                downloadNumber++;
                downloadedBytes += file.Size;
                progress?.Report(($"{downloadLabel} · {downloadedBytes}/{totalDownloadBytes} bytes", .4 + .48 * downloadNumber / Math.Max(1, update.ChangedFiles.Count)));
            }

            await LaunchControl.CheckpointAsync(progress, token);
            progress?.Report(("Aplicando archivos del modpack", .89));
            var changedPaths = update.ChangedFiles.Select(f => NormalizePath(f.Path)).ToHashSet(FileSystemPathPolicy.Comparer);
            var affected = update.Manifest.Files.Select(x => NormalizePath(x.Path)).Where(changedPaths.Contains)
                .Concat(update.RemovedFiles).Distinct(FileSystemPathPolicy.Comparer).ToArray();
            var backedUp = new List<(string relative, string backup, bool existed)>();
            try
            {
                foreach (var relative in affected)
                {
                    token.ThrowIfCancellationRequested();
                    var target = Target(relative);
                    var backup = SafeTargetPath(backups, relative);
                    var existed = File.Exists(target);
                    if (existed)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                        File.Copy(target, backup, true);
                    }
                    backedUp.Add((relative, backup, existed));
                }

                foreach (var file in update.ChangedFiles)
                {
                    token.ThrowIfCancellationRequested();
                    var relative = NormalizePath(file.Path);
                    var target = Target(relative);
                    var staged = SafeTargetPath(downloads, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(staged, target, true);
                }

                foreach (var relative in update.RemovedFiles)
                {
                    token.ThrowIfCancellationRequested();
                    var target = Target(relative);
                    if (File.Exists(target)) File.Delete(target);
                }

                var nextFiles = update.Manifest.Files.Select(x => new ManagedPackFile
                {
                    Path = NormalizePath(x.Path), Size = x.Size, Sha256 = x.Sha256.ToLowerInvariant(), Url = x.Url, SourceKey = GitHubModResolver.SourceKey(x)
                }).ToList();
                if (update.FloatingOnly && oldState is not null)
                {
                    var floating = update.Manifest.Files.Where(GitHubModResolver.IsLatest).Select(f => NormalizePath(f.Path)).ToHashSet(FileSystemPathPolicy.Comparer);
                    nextFiles = oldState.Files.Where(f => !floating.Contains(f.Path)).Concat(nextFiles.Where(f => floating.Contains(f.Path))).ToList();
                }
                var nextState = new ManagedPackState
                {
                    PackId = pack.Slug,
                    Version = update.Manifest.Version,
                    Overrides = update.PreservedOverrides.ToList(),
                    Files = nextFiles
                };
                var newStatePath = Path.Combine(workspace, StateFileName);
                await File.WriteAllTextAsync(newStatePath, JsonSerializer.Serialize(nextState, _json), token);
                token.ThrowIfCancellationRequested();
                File.Copy(newStatePath, oldStatePath + ".next", true);
                File.Move(oldStatePath + ".next", oldStatePath, true);
            }
            catch (Exception original)
            {
                var failures = new List<Exception>();
                foreach (var item in backedUp.AsEnumerable().Reverse())
                {
                    try
                    {
                        var target = Target(item.relative);
                        if (item.existed)
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            if (File.Exists(item.backup)) File.Copy(item.backup, target, true);
                        }
                        else if (File.Exists(target)) File.Delete(target);
                    }
                    catch (Exception restoreError) { failures.Add(restoreError); }
                }
                if (failures.Count > 0)
                {
                    keepBackups = true;
                    throw new PackRecoveryException(backups, new AggregateException([original, .. failures]));
                }
                throw;
            }
            // The file transaction is committed; notification/log failures cannot roll it back.
            progress?.Report(($"Modpack actualizado · {update.Manifest.Version}", 1));
            _log.Info($"Manifest applied: {pack.Slug} {update.Manifest.Version}; downloaded={update.ChangedFiles.Count}, removed={update.RemovedFiles.Count}");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Only completed, verified staging files are eligible. Backups and live files never enter the cache.
            if (verified.Count > 0 && progress is LaunchControl control && await control.KeepAsync(verified.Sum(item => item.size)))
            {
                InstallationDataService.RejectLinks(cacheDirectory);
                Directory.CreateDirectory(cacheDirectory);
                foreach (var item in verified)
                {
                    InstallationDataService.RejectLinks(item.cache);
                    if (!File.Exists(item.cache)) File.Move(item.staged, item.cache);
                }
            }
            throw;
        }
        catch (Exception ex)
        {
            _log.Error($"GitHub manifest update failed for {pack.Slug}", ex);
            throw;
        }
        finally
        {
            try { if (!keepBackups && Directory.Exists(workspace)) Directory.Delete(workspace, true); } catch (Exception ex) { _log.Error("Could not clean manifest staging files", ex); }
        }
    }

    private void ValidateManifest(PackDefinition pack, PackManifest manifest)
    {
        if (manifest.SchemaVersion is not (1 or 2)) throw new InvalidDataException($"Versión de manifiesto no compatible: {manifest.SchemaVersion}.");
        if (!manifest.PackId.Equals(pack.Slug, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("El manifiesto pertenece a otra edición del modpack.");
        if (string.IsNullOrWhiteSpace(manifest.Version) || manifest.Version.Length > 64) throw new InvalidDataException("El manifiesto no contiene una versión válida.");
        if (string.IsNullOrWhiteSpace(manifest.MinecraftVersion) || string.IsNullOrWhiteSpace(manifest.FabricLoaderVersion)) throw new InvalidDataException("Faltan las versiones de Minecraft o Fabric en el manifiesto.");
        if (manifest.JavaVersion is < 17 or > 99) throw new InvalidDataException("La versión de Java del manifiesto no es válida.");
        if (manifest.Files is null) throw new InvalidDataException("El manifiesto no contiene una lista de archivos.");
        var paths = new HashSet<string>(FileSystemPathPolicy.Comparer);
        foreach (var file in manifest.Files)
        {
            ValidateFile(file);
            if (file.GitHub is not null && manifest.SchemaVersion < 2) throw new InvalidDataException("Los mods latest requieren un manifiesto de versión 2.");
            if (!paths.Add(NormalizePath(file.Path))) throw new InvalidDataException($"El manifiesto repite la ruta «{file.Path}».");
        }
    }

    private static void ValidateFile(PackManifestFile file)
    {
        ValidateManagedPath(file.Path);
        if (file.GitHub is not null) GitHubModResolver.Validate(file);
        if (file.Size < 0 || !Regex.IsMatch(file.Sha256 ?? "", "^[a-fA-F0-9]{64}$")) throw new InvalidDataException($"Tamaño o SHA-256 incorrecto para «{file.Path}».");
        if (!Uri.TryCreate(file.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw new InvalidDataException($"URL HTTPS inválida para «{file.Path}».");
    }

    private static void ValidateManagedPath(string relative)
    {
        var path = NormalizePath(relative);
        var parts = path.Split('/');
        if (parts.Length < 2 || !ManagedRoots.Contains(parts[0]) || parts.Any(x => x is "" or "." or "..") || path.Contains(':') || path.Contains('\0'))
            throw new InvalidDataException($"Ruta no permitida en el manifiesto: «{relative}».");
        if (ProtectedRoots.Contains(parts[0]) || ProtectedFiles.Contains(path)) throw new InvalidDataException($"El manifiesto intenta reemplazar datos personales: «{relative}».");
    }

    private static string RepairTargetPath(string root, string relative, bool metadata = false)
    {
        if (!metadata) ValidateManagedPath(relative);
        var target = SafeTargetPath(root, relative);
        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        for (var current = target; ; current = Path.GetDirectoryName(current)!)
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("La reparación no puede atravesar enlaces de archivos o carpetas. Revisa la ruta de instalación.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            if (current.Equals(normalizedRoot, FileSystemPathPolicy.Comparison)) break;
        }
        return target;
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/');

    private string PackTargetPath(string slug, string relative, bool repair = false)
    {
        var root = LauncherPaths.IsProfileConfigPath(relative) ? _paths.ProfileConfigDirectory(slug) : _paths.Instance(slug);
        return repair ? RepairTargetPath(root, relative) : SafeTargetPath(root, relative);
    }

    private static string SafeTargetPath(string root, string relative)
    {
        var normalizedRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!target.StartsWith(normalizedRoot, FileSystemPathPolicy.Comparison)) throw new InvalidDataException("Una ruta del manifiesto sale del directorio de la instancia.");
        return target;
    }

    private static ManagedPackState? ReadState(string path, string packId)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var state = JsonSerializer.Deserialize<ManagedPackState>(File.ReadAllText(path));
            return state is not null && state.PackId.Equals(packId, StringComparison.OrdinalIgnoreCase) ? state : null;
        }
        catch { return null; }
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, token);
        return Convert.ToHexString(hash);
    }
}

public sealed class PackRecoveryException(string directory, Exception inner)
    : IOException($"No se pudo restaurar algún archivo. La copia de recuperación se conserva en: {directory}", inner);
