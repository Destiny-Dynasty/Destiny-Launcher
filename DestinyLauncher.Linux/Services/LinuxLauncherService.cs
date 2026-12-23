using System.Text.Json;
using CmlLib.Core.Auth;
using DestinyLauncher.Linux;
using DestinyLauncher.Models;
using XboxAuthNet.OAuth.CodeFlow;

namespace DestinyLauncher.Services;

public sealed record PackCatalogEntry(PackEdition Edition, string Name, string Version, string MinecraftVersion, int JavaVersion)
{
    internal PackUpdateCheck? Check { get; init; }
}
public sealed record LauncherAccountProfile(string Id, string Username);

/// <summary>Linux entry point for shared launcher settings and the public pack catalog.</summary>
public sealed class LinuxLauncherService : IDisposable
{
    private readonly ConfigService _config;
    private readonly GitHubPackUpdater _packUpdater;
    private readonly DataPackageService _dataPackages;
    private readonly InstallationDataService _installations;
    private readonly AppLogger _log;
    private readonly MicrosoftAccountService _microsoft;
    private readonly LauncherPaths _paths;
    private LauncherConfig _settings;

    public LauncherPaths Paths => _paths;
    public LauncherConfig Settings => _settings;
    public bool StaffVisible => StaffAllowed || !string.IsNullOrEmpty(_config.InstalledVersion("destiny-staff"));
    public bool StaffAllowed { get; private set; }

    public LinuxLauncherService(string? dataRoot = null) : this(dataRoot, null) { }

    internal LinuxLauncherService(string? dataRoot, HttpClient? packHttp)
    {
        _paths = new LauncherPaths(dataRoot);
        _paths.Ensure();
        var hasSettings = File.Exists(_paths.ConfigFile);
        _config = new ConfigService(_paths);
        _settings = _config.Load();
        if (dataRoot is not null && !hasSettings) _settings.InstallDirectory = _paths.InstallDirectory;
        _paths.SetInstallDirectory(_settings.InstallDirectory);
        _log = new AppLogger(_paths);
        _packUpdater = new GitHubPackUpdater(_paths, _log, packHttp);
        _dataPackages = new DataPackageService(_paths, _log, packHttp);
        _installations = new InstallationDataService(_paths);
        _microsoft = new MicrosoftAccountService(_paths, _ => new LinuxSecretServiceStorage(scope: _paths.Root));
    }

    internal IReadOnlyDictionary<PackEdition, Exception> CatalogErrors { get; private set; } = new Dictionary<PackEdition, Exception>();

    internal static bool CanPlayInstalled(Exception? error) => error is null or OperationCanceledException
        or HttpRequestException { StatusCode: null or >= System.Net.HttpStatusCode.InternalServerError };

    internal string InstalledVersion(PackEdition edition) => _config.InstalledVersion(edition switch
    {
        PackEdition.DestinyLite => "destiny-lite",
        PackEdition.DestinyStaff => "destiny-staff",
        _ => "destiny"
    });

    public async Task<IReadOnlyList<PackCatalogEntry>> RefreshCatalogAsync(CancellationToken cancellationToken = default)
    {
        // One unreachable edition must not make all other editions unavailable.
        var editions = new List<PackEdition> { PackEdition.Destiny, PackEdition.DestinyLite };
        if (StaffVisible) editions.Add(PackEdition.DestinyStaff);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var results = await Task.WhenAll(editions.Select(async edition =>
        {
            var pack = GetPack(edition);
            try
            {
                var manifest = await _packUpdater.ReadManifestAsync(pack, deadline.Token);
                return (edition, entry: (PackCatalogEntry?)new PackCatalogEntry(edition, pack.Name, manifest.Version,
                    manifest.MinecraftVersion, manifest.JavaVersion) { Check = new PackUpdateCheck(manifest, [], [], []) }, error: (Exception?)null);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                return (edition, entry: (PackCatalogEntry?)null, error: (Exception?)ex);
            }
        }));
        cancellationToken.ThrowIfCancellationRequested();
        CatalogErrors = results.Where(r => r.entry is null).ToDictionary(r => r.edition, r => r.error!);
        return results.Where(r => r.entry is not null).Select(r => r.entry!).ToArray();
    }

    public void SelectEdition(PackEdition edition)
    {
        if (edition is not (PackEdition.Destiny or PackEdition.DestinyLite) && !(edition == PackEdition.DestinyStaff && StaffVisible))
            throw new ArgumentOutOfRangeException(nameof(edition), "Esta compilación solo muestra las variantes públicas.");
        var next = CopySettings();
        next.SelectedEdition = edition;
        ApplySettings(next);
    }
    public void SetStaffAccess(bool allowed)
    {
        StaffAllowed = allowed;
        if (!StaffVisible && _settings.SelectedEdition == PackEdition.DestinyStaff) { _settings.SelectedEdition = PackEdition.Destiny; _config.Save(_settings); }
    }

    public IReadOnlyList<LauncherAccountProfile> MicrosoftProfiles()
    {
        if (!File.Exists(Path.Combine(_paths.Root, "microsoft-accounts.bin")) && string.IsNullOrEmpty(_settings.MicrosoftAccountId)) return [];
        return _microsoft.Profiles().Select(profile => new LauncherAccountProfile(profile.Id, profile.Username)).ToArray();
    }

    public void ForgetMicrosoft(IEnumerable<string> ids) => _microsoft.ForgetMany(ids);

    public async Task<LauncherAccountProfile> SignInMicrosoftAsync(IWebUI web, string redirectUri,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default, bool makeActive = true)
    {
        var session = await _microsoft.SignInAsync(web, redirectUri, progress, cancellationToken);
        File.WriteAllText(Path.Combine(_paths.Root, "microsoft-accounts.bin"), "Credential stored in Secret Service.");
        if (makeActive)
        {
            _settings.MicrosoftAccountId = session.UUID!;
            _settings.PlayerName = session.Username!;
            _config.Save(_settings);
        }
        return new LauncherAccountProfile(session.UUID!, session.Username!);
    }

    public void SignOutMicrosoft()
    {
        if (string.IsNullOrWhiteSpace(_settings.MicrosoftAccountId)) return;
        _microsoft.Forget(_settings.MicrosoftAccountId);
        _settings.MicrosoftAccountId = "";
        if (!LauncherConfig.ValidPlayerName(_settings.PlayerName)) _settings.PlayerName = "";
        _config.Save(_settings);
    }

    public void SetInstallDirectory(string? path)
    {
        _paths.SetInstallDirectory(path);
        SetStaffAccess(StaffAllowed);
    }

    public void RegisterExistingInstallations() => _installations.RegisterConfigured(_settings.InstallDirectory, StaffVisible);
    public void RemoveInstance(string slug)
    {
        _installations.RemoveInstance(_paths.Instance(slug));
        if (slug == "destiny-staff") SetStaffAccess(StaffAllowed);
    }

    public void SaveSettings() => _config.Save(_settings);

    internal LauncherConfig CopySettings() =>
        JsonSerializer.Deserialize<LauncherConfig>(JsonSerializer.Serialize(_settings))!;

    internal void ApplySettings(LauncherConfig settings)
    {
        var previousPath = _paths.InstallDirectory;
        _paths.SetInstallDirectory(settings.InstallDirectory);
        try
        {
            if (settings.SelectedEdition == PackEdition.DestinyStaff && !StaffVisible)
                settings.SelectedEdition = PackEdition.Destiny;
            _config.Save(settings);
            _settings = settings;
        }
        catch
        {
            _paths.SetInstallDirectory(previousPath);
            throw;
        }
    }

    public async Task RepairPackAsync(PackEdition edition, bool removeThirdPartyMods,
        IProgress<(string status, double value)>? progress = null, CancellationToken cancellationToken = default)
    {
        var pack = GetPack(edition);
        var manifest = await _packUpdater.ReadManifestAsync(pack, cancellationToken);
        await _packUpdater.RepairAsync(pack, manifest, removeThirdPartyMods, progress, cancellationToken);
        _config.SaveInstalled(pack.Slug, manifest.Version, manifest.JavaVersion);
    }

    public async Task<PackUpdateCheck> InstallOrUpdatePackAsync(PackEdition edition,
        IProgress<(string status, double value)>? progress = null, CancellationToken cancellationToken = default)
    {
        var pack = GetPack(edition);
        var manifest = await _packUpdater.ReadManifestAsync(pack, cancellationToken);
        return await CommitPackAsync(pack, manifest, progress, cancellationToken);
    }

    private async Task<PackUpdateCheck> CommitPackAsync(PackDefinition pack, PackManifest manifest,
        IProgress<(string status, double value)>? progress, CancellationToken cancellationToken)
    {
        var installed = _config.InstalledVersion(pack.Slug);
        var update = await _packUpdater.PrepareForPlayAsync(pack, manifest, installed, progress, cancellationToken);
        if (installed != manifest.Version || update.HasChanges)
        {
            await _packUpdater.ApplyAsync(pack, update, progress, cancellationToken);
            // Complete registration after a successful commit, even if launch was cancelled meanwhile.
            if (string.IsNullOrWhiteSpace(installed))
                await MinecraftService.InitializeNewInstanceAsync(_paths.GameDirectory, CancellationToken.None);
            _config.SaveInstalled(pack.Slug, manifest.Version, manifest.JavaVersion);
        }
        _installations.Register(_paths.Instance(pack.Slug), restoreMissingMarker: true);
        return update;
    }

    internal async Task<PackManifest?> PreparePackForPlayAsync(PackDefinition pack,
        IProgress<(string status, double value)> progress, CancellationToken cancellationToken)
    {
        var installed = _config.InstalledVersion(pack.Slug);
        var available = !string.IsNullOrWhiteSpace(installed);
        PackManifest? manifest = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try { manifest = await _packUpdater.ReadManifestAsync(pack, timeout.Token); }
        catch (HttpRequestException ex) when (available && CanPlayInstalled(ex))
        {
            _log.Info($"Manifest unavailable, using local {pack.Slug} {installed}.");
        }
        catch (OperationCanceledException) when (available && !cancellationToken.IsCancellationRequested)
        {
            _log.Info($"Manifest timeout, using local {pack.Slug} {installed}.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (manifest is not null) await CommitPackAsync(pack, manifest, progress, cancellationToken);
        pack.Version = manifest?.Version ?? installed;
        pack.JavaVersion = manifest?.JavaVersion ?? _config.InstalledJavaVersion(pack.Slug);
        return manifest;
    }

    internal async Task<PackManifest> InstallGameAsync(PackEdition edition,
        IProgress<(string status, double value)> progress, CancellationToken token)
    {
        if (edition == PackEdition.DestinyStaff && !StaffAllowed)
            throw new UnauthorizedAccessException(StaffLaunch.Denial(true, true));
        var pack = GetPack(edition);
        var manifest = await _packUpdater.ReadManifestAsync(pack, token);
        await new MinecraftService(_paths, _log).InstallRuntimeAsync(manifest, progress, token);
        await CommitPackAsync(pack, manifest, progress, token);
        _settings.MinecraftVersion = manifest.MinecraftVersion;
        _settings.FabricLoaderVersion = manifest.FabricLoaderVersion;
        _config.Save(_settings);
        await DownloadMapAsync(edition, manifest.DataPackages, progress, token);
        token.ThrowIfCancellationRequested();
        return manifest;
    }

    public async Task<MinecraftGameSession> LaunchOfflineAsync(PackEdition edition, string playerName,
        IProgress<(string status, double value)> progress, CancellationToken cancellationToken = default)
    {
        if (!LauncherConfig.ValidPlayerName(playerName))
            throw new InvalidOperationException("El nombre offline debe tener de 3 a 16 letras, números o guiones bajos.");
        if (!string.IsNullOrWhiteSpace(_settings.MicrosoftAccountId))
            throw new InvalidOperationException("Cierra la sesión Microsoft antes de iniciar un perfil offline.");

        return await LaunchCoreAsync(edition, playerName, null, progress, cancellationToken);
    }

    public async Task<MinecraftGameSession> LaunchMicrosoftAsync(PackEdition edition,
        IProgress<(string status, double value)> progress, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.MicrosoftAccountId))
            throw new InvalidOperationException("Inicia sesión con Microsoft antes de jugar con una cuenta premium.");
        MSession session;
        try { session = await _microsoft.RefreshAsync(_settings.MicrosoftAccountId, null, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) { throw new InvalidOperationException(MicrosoftAccountService.FriendlyError(ex), ex); }
        return await LaunchCoreAsync(edition, session.Username!, session, progress, cancellationToken);
    }

    private async Task<MinecraftGameSession> LaunchCoreAsync(PackEdition edition, string playerName, MSession? session,
        IProgress<(string status, double value)> progress, CancellationToken cancellationToken)
    {
        if (edition == PackEdition.DestinyStaff && !StaffAllowed)
            throw new UnauthorizedAccessException(StaffLaunch.Denial(true, true));
        var pack = GetPack(edition);
        var manifest = await PreparePackForPlayAsync(pack, progress, cancellationToken);
        await DownloadMapAsync(edition, manifest?.DataPackages, progress, cancellationToken);
        await LaunchControl.CheckpointAsync(progress, cancellationToken);
        var config = new LauncherConfig
        {
            PlayerName = playerName,
            MicrosoftAccountId = session is null ? "" : _settings.MicrosoftAccountId,
            SelectedEdition = edition,
            InstallDirectory = _settings.InstallDirectory,
            RamGb = _settings.RamGb,
            JavaArguments = _settings.JavaArguments,
            AutoJoinServer = _settings.AutoJoinServer,
            DiscordRichPresence = _settings.DiscordRichPresence,
            WindowMode = _settings.WindowMode,
            GameWidth = _settings.GameWidth,
            GameHeight = _settings.GameHeight,
            MinecraftVersion = manifest?.MinecraftVersion ?? _settings.MinecraftVersion,
            FabricLoaderVersion = manifest?.FabricLoaderVersion ?? _settings.FabricLoaderVersion
        };
        _settings.PlayerName = playerName;
        _config.Save(_settings);
        progress.Report(("Preparando Minecraft", 0));
        return await new MinecraftService(_paths, _log).PrepareAndLaunchAsync(config, pack, progress, cancellationToken, session);
    }

    /// <summary>
    /// The world map packages of the manifest, as on Windows (same «DownloadMapPackages» setting in launcher.json, same
    /// defaults). A failure never cancels the game: it is logged and reported, and the game bakes whatever is missing.
    /// </summary>
    private async Task DownloadMapAsync(PackEdition edition, IReadOnlyList<DataPackageReference>? packages,
        IProgress<(string status, double value)> progress, CancellationToken cancellationToken)
    {
        if (packages is not { Count: > 0 } || !_settings.DownloadsMap(edition))
        {
            progress.Report((LaunchDownloadInfo.MapSkipped, 0));
            return;
        }
        const string warning = "No se pudo actualizar el mapa del mundo; el juego genera lo que falte";
        try
        {
            var result = await _dataPackages.SyncAsync(packages, progress, cancellationToken);
            if (result.Skipped.Count > 0) progress.Report((warning, 1));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _log.Error("World map download failed; launching without it", ex);
            progress.Report((warning, 1));
        }
    }

    private PackDefinition GetPack(PackEdition edition) => edition switch
    {
        PackEdition.Destiny => new PackDefinition(),
        PackEdition.DestinyLite => new PackDefinition { Name = "Destiny Lite", Slug = "destiny-lite" },
        PackEdition.DestinyStaff when StaffVisible => new PackDefinition { Name = "Destiny Staff", Slug = "destiny-staff" },
        _ => throw new ArgumentOutOfRangeException(nameof(edition), "Esta compilación solo muestra las variantes públicas.")
    };

    public void Dispose() { }
}
