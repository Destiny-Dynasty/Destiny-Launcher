using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;
using CmlLib.Core.ModLoaders.FabricMC;
using CmlLib.Core.VersionLoader;
using CmlLib.Core.FileExtractors;
using DestinyLauncher.Models;

namespace DestinyLauncher.Services;
public sealed class MinecraftService
{
    private static readonly HttpClient FabricMetaClient = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly LauncherPaths _paths; private readonly AppLogger _log;
    public MinecraftService(LauncherPaths paths, AppLogger log) { _paths = paths; _log = log; }
    public async Task<MinecraftGameSession> PrepareAndLaunchAsync(LauncherConfig config, PackDefinition pack, IProgress<(string status, double value)> progress, CancellationToken token, MSession? authenticatedSession = null)
    {
        MemoryPolicy.System.Validate(config.RamGb);
        JavaArguments.ValidateMemoryOverrides(config.JavaArguments);
        var preparation = Stopwatch.StartNew();
        var modFolder = Path.Combine(_paths.Instance(pack.Slug), "mods");
        InstallationDataService.RejectLinks(modFolder);
        Directory.CreateDirectory(modFolder);
        var server = config.AutoJoinServer ? await DestinyServer.ReadAsync(_paths, token) : null;
        var options = CreateLaunchOptions(config, authenticatedSession, modFolder, server);
        await new SharedGameDataMigration(_paths).MigrateAsync(token);
        options.JavaPath = await EnsureJavaAsync(pack.JavaVersion, progress, token);
        _log.Info($"Using managed Java {pack.JavaVersion}: {options.JavaPath}");
        var profileContext = await GameProfileSession.BeginAsync(_paths, pack.Slug, token);
        GameProfileSession? profileSession = profileContext;
        MinecraftGameSession? startedSession = null;
        try
        {
            using var gameClient = LaunchControl.Client(progress, token);
            var (launcher, instance, profile, loaderVersion) = await PrepareFilesAsync(config.MinecraftVersion, config.FabricLoaderVersion, gameClient, progress, token);
            config.FabricLoaderVersion = loaderVersion;
            progress.Report(("Iniciando Minecraft", 1));
            await GameOptionsFile.SetFullscreenAsync(instance.BasePath, config.WindowMode == GameWindowMode.Fullscreen, token);
            var process = await launcher.BuildProcessAsync(profile, options, token);
            if (OperatingSystem.IsWindows())
                JavaArguments.CorrectWindowsQuoting(process.StartInfo, options.ExtraJvmArguments.SelectMany(a => a.Values));
            _log.Info($"Minecraft preparation completed in {preparation.Elapsed.TotalSeconds:F2}s.");
            token.ThrowIfCancellationRequested();
            _log.Info($"Starting Minecraft: {config.PlayerName}, {profile}, {pack.Name}, {config.WindowMode}, {config.GameWidth}x{config.GameHeight}");
            var presence = MinecraftPresenceSignal.Attach(process.StartInfo, config.DiscordRichPresence);
            startedSession = MinecraftGameSession.Start(process, profileContext, presence);
            await profileContext.AttachProcessAsync(startedSession.Process, CancellationToken.None);
            token.ThrowIfCancellationRequested();
            profileSession = null;
            return startedSession;
        }
        catch
        {
            if (startedSession is not null)
            {
                using var session = startedSession;
                await MinecraftGameSession.StopStartupAsync(session.Process);
            }
            if (profileSession is not null) await profileSession.CompleteAsync(aborted: true);
            throw;
        }
    }

    // Complete the shared runtime before committing the modpack version. No player
    // identity, profile swap, session history or game process is needed for this step.
    internal async Task InstallRuntimeAsync(PackManifest manifest, IProgress<(string status, double value)> progress, CancellationToken token)
    {
        await new SharedGameDataMigration(_paths).MigrateAsync(token);
        await EnsureJavaAsync(manifest.JavaVersion, progress, token);
        using var fileLock = SharedGameDirectoryLock.Acquire(_paths, "Cierra Minecraft antes de instalar el juego.");
        using var client = LaunchControl.Client(progress, token);
        await PrepareFilesAsync(manifest.MinecraftVersion, manifest.FabricLoaderVersion, client, progress, token);
        progress.Report(("Preparando modpack", 0));
    }

    private async Task<string> EnsureJavaAsync(int javaVersion, IProgress<(string status, double value)> progress, CancellationToken token)
    {
        try { return await new JavaRuntimeService(_paths, _log).EnsureAsync(javaVersion, progress, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { throw new JavaRuntimeException($"No se pudo preparar Java {javaVersion}. Comprueba la conexión y el espacio disponible y vuelve a intentarlo.", ex); }
    }

    private async Task<(MinecraftLauncher, MinecraftPath, string, string)> PrepareFilesAsync(
        string minecraftVersion, string loaderVersion, HttpClient gameClient,
        IProgress<(string status, double value)> progress, CancellationToken token)
    {
        var instance = new MinecraftPath(_paths.GameDirectory);
        progress.Report(("Consultando Fabric estable para Minecraft " + minecraftVersion, .7));
        loaderVersion = await GetLatestStableFabricAsync(minecraftVersion, loaderVersion, token);
        _log.Info($"Using Fabric Loader {loaderVersion} for Minecraft {minecraftVersion}.");
        var parameters = MinecraftLauncherParameters.CreateDefault(instance, gameClient);
        UseManagedRuntime(parameters);
        parameters.GameInstaller = new StagedGameInstaller(parameters.GameInstaller!, progress);
        // Complete local metadata needs no Mojang version-list download on every launch.
        if (HasLocalProfile(instance, minecraftVersion, null)
            && HasLocalProfile(instance, FabricProfile(minecraftVersion, loaderVersion), minecraftVersion))
            parameters.VersionLoader = new LocalJsonVersionLoader(instance);
        var launcher = new MinecraftLauncher(parameters);
        var lastDownloadProgress = -250L;
        var downloadClock = Stopwatch.StartNew();
        launcher.ByteProgressChanged += (_, e) =>
        {
            if (e.TotalBytes <= 0) return;
            var now = downloadClock.ElapsedMilliseconds;
            var previous = Interlocked.Read(ref lastDownloadProgress);
            if (e.ProgressedBytes < e.TotalBytes && (now - previous < 250 || Interlocked.CompareExchange(ref lastDownloadProgress, now, previous) != previous)) return;
            progress.Report(($"Descargando Minecraft · {e.ProgressedBytes}/{e.TotalBytes} bytes", .05 + (double)e.ProgressedBytes / e.TotalBytes * .55));
        };
        progress.Report(("Instalando Fabric " + loaderVersion, .74));
        var fabric = new FabricInstaller(gameClient);
        var profile = await PrepareFabricAsync(launcher, fabric, instance, minecraftVersion, loaderVersion, progress, token);
        await LaunchControl.CheckpointAsync(progress, token);
        return (launcher, instance, profile, loaderVersion);
    }

    internal static MLaunchOption CreateLaunchOptions(LauncherConfig config, MSession? authenticatedSession = null, string? modsFolder = null, ServerSettings? server = null) => new()
    {
        Session = ResolveSession(config, authenticatedSession),
        MaximumRamMb = checked(config.RamGb * 1024),
        ServerIp = config.AutoJoinServer && server is { AutoJoinEnabled: true, Maintenance: false } ? server.Address : null,
        ServerPort = server?.Port ?? 25565,
        ScreenWidth = config.GameWidth,
        ScreenHeight = config.GameHeight,
        FullScreen = config.WindowMode == GameWindowMode.Fullscreen,
        // Explicitly replace CmlLib's extra tuning defaults. Mandatory profile/platform
        // arguments remain intact; empty user text deliberately means no extra JVM flags.
        ExtraJvmArguments = [new MArgument(CreateExtraJvmArguments(config.JavaArguments, modsFolder))]
    };

    internal static string[] CreateExtraJvmArguments(string? userArguments, string? modsFolder)
    {
        var parsed = JavaArguments.Parse(userArguments);
        if (modsFolder is null) return parsed;
        if (parsed.Any(argument => argument.StartsWith("-Dfabric.modsFolder=", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("La carpeta de mods la controla el perfil seleccionado; quita fabric.modsFolder de los argumentos Java personalizados.");
        return ["-Dfabric.modsFolder=" + Path.GetFullPath(modsFolder), .. parsed];
    }

    internal static MSession ResolveSession(LauncherConfig config, MSession? session)
    {
        if (string.IsNullOrEmpty(config.MicrosoftAccountId)) return MSession.CreateOfflineSession(config.PlayerName);
        if (session is null) throw new InvalidOperationException("Inicia sesión con Microsoft para jugar con esta cuenta.");
        MinecraftSessionValidator.Validate(session);
        if (!string.Equals(session.UUID, config.MicrosoftAccountId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La sesión no corresponde a la cuenta seleccionada.");
        return session;
    }

    internal static void UseManagedRuntime(MinecraftLauncherParameters parameters)
    {
        // Minecraft 1.20.1 requests Java 17. Our pack requirement replaces that runtime,
        // while leaving all asset, library and native extraction intact.
        var extractors = parameters.FileExtractors ?? throw new InvalidOperationException("No se configuraron los archivos de Minecraft.");
        foreach (var extractor in extractors.Where(e => e is JavaFileExtractor or LegacyJavaFileExtractor).ToArray())
            extractors.Remove(extractor);
    }

    internal static async Task InitializeNewInstanceAsync(string instance, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var options = Path.Combine(instance, "options.txt");
        // Never reset preferences in existing instances, including retries and updates.
        if (File.Exists(options) || File.Exists(Path.Combine(instance, "destiny-installed.json"))) return;
        Directory.CreateDirectory(instance);
        var temporary = Path.Combine(instance, $".destiny-options-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, "lang:es_es\n", new System.Text.UTF8Encoding(false), token);
            token.ThrowIfCancellationRequested();
            try { File.Move(temporary, options, overwrite: false); }
            catch (IOException) when (File.Exists(options)) { } // Preserve an options file created meanwhile.
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static async Task<string> PrepareFabricAsync(MinecraftLauncher launcher, FabricInstaller installer, MinecraftPath instance,
        string minecraftVersion, string loaderVersion, IProgress<(string status, double value)> progress, CancellationToken token)
    {
        var expected = FabricProfile(minecraftVersion, loaderVersion);
        var profile = HasLocalProfile(instance, expected, minecraftVersion) ? expected
            : await InstallFabricAsync(installer, instance, minecraftVersion, loaderVersion, token);
        // FabricInstaller only writes profile JSON. Resolve and install its inherited files
        // (including the loader, intermediary and ASM) before constructing the Java classpath.
        progress.Report(("Preparando bibliotecas de Fabric", .8));
        await launcher.InstallAsync(profile, token);
        return profile;
    }

    private static string FabricProfile(string minecraftVersion, string loaderVersion) => $"fabric-loader-{loaderVersion}-{minecraftVersion}";
    internal static bool HasLocalProfile(MinecraftPath path, string id, string? parent)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path.GetVersionJsonPath(id)));
            var root = json.RootElement;
            return root.GetProperty("id").GetString() == id && root.TryGetProperty("mainClass", out var main) && !string.IsNullOrWhiteSpace(main.GetString())
                && (parent is null || (root.GetProperty("inheritsFrom").GetString() == parent && root.GetProperty("libraries").GetArrayLength() > 0));
        }
        catch { return false; }
    }

    internal static async Task<string> InstallFabricAsync(FabricInstaller installer, MinecraftPath instance, string minecraftVersion, string loaderVersion, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // The (gameVersion, path, string) overload means a custom PROFILE NAME, not a loader
        // version; it silently selects the latest loader instead of the requested stable one.
        var profile = await installer.Install(minecraftVersion, loaderVersion, instance);
        token.ThrowIfCancellationRequested();
        return profile;
    }

    private async Task<string> GetLatestStableFabricAsync(string minecraftVersion, string fallback, CancellationToken token)
    {
        var cacheFile = Path.Combine(_paths.Cache, "fabric-stable-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(minecraftVersion))) + ".json");
        try
        {
            if (File.Exists(cacheFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) < TimeSpan.FromHours(24))
            {
                using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(cacheFile, token));
                var cached = saved.RootElement.GetProperty("loader").GetString();
                if (Version.TryParse(cached, out _)) return cached!;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { }
        try
        {
            using var response = await FabricMetaClient.GetAsync($"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(minecraftVersion)}", token);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.TryGetProperty("loader", out var loader)
                    && loader.TryGetProperty("stable", out var stable)
                    && stable.ValueKind == JsonValueKind.True
                    && loader.TryGetProperty("version", out var version)
                    && version.ValueKind == JsonValueKind.String)
                {
                    var resolved = version.GetString()!;
                    try { await File.WriteAllTextAsync(cacheFile, JsonSerializer.Serialize(new { loader = resolved }), token); }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
                    return resolved;
                }
            }
            throw new InvalidDataException("Fabric Meta no devolvió una versión estable.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _log.Info($"Fabric Meta could not be reached; using manifest/config version {fallback}. {ex.Message}");
            return fallback;
        }
    }
}
