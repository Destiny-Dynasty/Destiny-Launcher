using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

namespace DestinyLauncher.Linux;

public sealed partial class MainWindow : Window
{
    private readonly ServerGemClock _gemClock = new();
    private readonly DispatcherTimer _gemTimer = new() { Interval = ServerGemClock.Interval };

    private void UpdateGemPlayback()
    {
        var play = !_uiLifetime.IsCancellationRequested && !App.IsVisualAudit && IsVisible && HomeView.IsVisible && SpinningGem.IsVisible
            && IsActive && WindowState != WindowState.Minimized;
        if (play == _gemTimer.IsEnabled) return;
        if (play)
        {
            _gemClock.Resume();
            _gemTimer.Start();
        }
        else
        {
            _gemTimer.Stop();
            _gemClock.Pause();
        }
    }

    private void SetGemFrame(int frame)
    {
        var move = (TranslateTransform)GemAtlas.RenderTransform!;
        (move.X, move.Y) = ServerGemClock.Offset(frame);
    }

    private void ShowServerStatus(ServerStatus status)
    {
        ServerLabel.Text = status.State;
        ServerPlayers.Text = status.Players;
        PlayerMetric.IsVisible = status.Players is not null;
        ToolTip.SetTip(ServerBadge, status.Detail);
        ServerDot.Fill = Brush(status.Color);
        StaticGem.IsVisible = !status.IsOnline;
        SpinningGem.IsVisible = status.IsOnline;
        if (status.IsOnline) GemAtlas.Source ??= LoadBitmap("Brand/server-emerald.png");
        UpdateGemPlayback();
    }

    private readonly LinuxNewsFeedService _newsFeed;
    private IReadOnlyList<LinuxNewsSlide> _newsSlides = [];
    private readonly LinuxLauncherService _launcher;
    private readonly LinuxDiscordLinkService _discord;
    private readonly LinuxPlayerHeadService _heads;
    private readonly bool _requestedStaff;
    private bool _discordChecked;
    private readonly DispatcherTimer _confirmationTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool _warning;
    private readonly DispatcherTimer _newsTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly CancellationTokenSource _uiLifetime = new();
    private CancellationTokenSource? _packCancellation;
    private LaunchControl? _control;
    private (string status, double value) _lastTransfer;
    private IReadOnlyDictionary<PackEdition, PackCatalogEntry> _catalog = new Dictionary<PackEdition, PackCatalogEntry>();
    private HeroVideoPlayer? _video;
    private Window? _activeDialog;
    private bool _gameRunning;
    private Bitmap? _smallEmblem, _liteEmblem, _staffEmblem;
    private int _newsIndex;
    private bool _settingsLoaded, _isBusy, _syncingRam, _checkingCatalog, _watchingServer;
    private bool _removingLauncher;
    private bool _allowClose;
    private string _page = "home";
    private Exception? _catalogError;
    private string? CatalogMessage => _catalogError is OperationCanceledException
        ? "Se agotó el tiempo para consultar la versión. Comprueba tu conexión."
        : _catalogError?.Message;
    private GameWindowMode _windowMode;
    private string _installationFolderName = "Destiny";

    public MainWindow() : this(null) { }
    public MainWindow(string? dataRoot) : this(dataRoot, new LinuxLauncherService(dataRoot)) { }
    internal MainWindow(string? dataRoot, LinuxLauncherService launcher)
    {
        InitializeComponent();
        _gemTimer.Tick += (_, _) => SetGemFrame(_gemClock.Frame);
        WaylandProperties.SetAppId(this, "destiny-launcher");
        if (App.IsVisualAudit) { Width = App.ExportWidth; Height = App.ExportHeight; }
        else if (Screens.Primary is { } screen)
        {
            Width = Math.Min(1000, screen.WorkingArea.Width / screen.Scaling * .94);
            Height = Math.Min(620, screen.WorkingArea.Height / screen.Scaling * .94);
            MinWidth = Math.Min(760, Width); MinHeight = Math.Min(500, Height);
        }
        _launcher = launcher;
        if (App.InitialEdition is { } initialEdition) _launcher.Settings.SelectedEdition = initialEdition;
        _heads = new LinuxPlayerHeadService(_launcher.Paths);
        _newsFeed = new LinuxNewsFeedService(_launcher.Paths);
        _newsSlides = LinuxNewsFeedService.BundledNews();
        _discord = new LinuxDiscordLinkService(_launcher.Paths);
        _requestedStaff = _launcher.Settings.SelectedEdition == PackEdition.DestinyStaff;
        _launcher.SetStaffAccess(false);
        foreach (var button in new[] { DestinyButton, LiteButton, StaffButton })
            if (button.Content is Grid artwork)
                artwork.SizeChanged += (_, _) => artwork.Clip = new RectangleGeometry(new Rect(artwork.Bounds.Size), 7, 7);
        DestinyButton.PointerEntered += (_, _) => DestinyArtwork.Opacity = 1;
        LiteButton.PointerEntered += (_, _) => LiteArtwork.Opacity = 1;
        DestinyButton.PointerExited += (_, _) => DestinyArtwork.Opacity = _launcher.Settings.SelectedEdition == PackEdition.Destiny ? 1 : .8;
        LiteButton.PointerExited += (_, _) => LiteArtwork.Opacity = _launcher.Settings.SelectedEdition == PackEdition.DestinyLite ? 1 : .8;
        StaffButton.PointerEntered += (_, _) => StaffArtwork.Opacity = 1;
        StaffButton.PointerExited += (_, _) => StaffArtwork.Opacity = _launcher.Settings.SelectedEdition == PackEdition.DestinyStaff ? 1 : .8;
        TestModeText.IsVisible = dataRoot is not null && !App.IsVisualAudit;
        LauncherVersionText.Text = $"v{LauncherVersion.Installed}";
        LoadArtwork();
        RefreshProfile();
        LoadSettings();
        UpdateVersions();
        ShowNews(0);
        _confirmationTimer.Tick += (_, _) => SetStatus("", "");
        _newsTimer.Tick += (_, _) => ShowNews((_newsIndex + 1) % _newsSlides.Count);
        if (!App.IsVisualAudit) _newsTimer.Start();
        ConfigureNewsInteraction();
        WindowFrame.SizeChanged += (_, _) =>
        {
            WindowFrame.Clip = new RectangleGeometry(new Rect(WindowFrame.Bounds.Size), 18, 18);
            ApplyResponsiveLayout();
        };
        HeroRegion.SizeChanged += (_, _) => ApplyResponsiveLayout();
        HomeView.SizeChanged += (_, _) => ApplyResponsiveLayout();
        EditionGrid.SizeChanged += (_, _) => UpdateEditionLayout();
        Opened += async (_, _) =>
        {
            ApplyResponsiveLayout();
            UpdateVideo();
            if (!App.IsVisualAudit) _ = CheckLauncherUpdateAsync();
            if (!App.IsVisualAudit && !_watchingServer)
            {
                _watchingServer = true;
                _ = DestinyServer.WatchAsync(_launcher.Paths, () => IsVisible && HomeView.IsVisible && WindowState != WindowState.Minimized, ShowServerStatus, _uiLifetime.Token);
            }
            SetPresence();
            if (App.IsVisualAudit)
            {
                if (App.ExportPage == "home") ShowServerStatus(ServerStatus.Online("play.example.org", 32, 100, 48));
                else if (App.ExportPage == "profile") _ = ShowProfileDialogAsync();
                else if (App.ExportPage == "manager") ManageInstallations_Click(null, new RoutedEventArgs());
                else if (App.ExportPage == "discord") _ = ShowDiscordAccessAsync();
                else if (App.ExportPage is "accounts" or "account-menu")
                {
                    _launcher.Settings.Accounts = ["DestinyPlayer", "Explorador"];
                    _launcher.Settings.PlayerName = "DestinyPlayer";
                    _launcher.Settings.MultiAccountEnabled = true;
                    if (App.ExportPage == "accounts") _ = ShowAccountsAsync();
                    else Profile_Click(null, new RoutedEventArgs());
                }
                else if (App.ExportPage == "add-account") _ = ShowAddAccountAsync();
                else if (App.ExportPage == "repair") _ = ShowRepairAsync();
                else if (App.ExportPage == "update") _ = ShowUpdatePreviewAsync();
                else if (App.ExportPage == "sessions") _ = PreviewSessionsAsync();
                else if (App.ExportPage == "game-running-link") ShowGameLinkAlert();
                else if (App.ExportPage == "download") PreviewLaunchDownload();
                else if (App.ExportPage == "file-access") _ = ShowFileAccessFailureAsync(new ProfileConfigurationAccessException(
                    "/home/jugador/.minecraft/versions/DestinyDynasty/config/opciones-del-modpack.toml", new IOException("Archivo en uso.")));
                else if (App.ExportPage == "game-menu") GameOptions_Click(null, new RoutedEventArgs());
                else if (App.ExportPage is "performance" or "connections") { ShowPage("settings"); SelectSettingsTab(App.ExportPage == "performance" ? "Performance" : "Accounts"); }
                else if (App.ExportPage == "settings-bottom") { ShowPage("settings"); await Task.Delay(50); SettingsScroll.ScrollToEnd(); }
                else ShowPage(App.ExportPage);
                await Task.Delay(250);
                ExportVisualAudit();
                if (App.ExportPage == "download") SetBusy(false);
                Close();
            }
        };
        Activated += (_, _) => { UpdateVideo(); UpdateNewsPlayback(); };
        Deactivated += (_, _) => { UpdateVideo(); _newsTimer.Stop(); SettleNewsTransition(); };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty || e.Property == IsVisibleProperty) { UpdateVideo(); UpdateNewsPlayback(); }
        };
        Closed += (_, _) => ReleaseResources();
        Closing += async (_, e) =>
        {
            if (_removingLauncher || _isBusy) { e.Cancel = true; return; }
            if (_allowClose || _page != "settings" || !SettingsHaveChanges()) return;
            e.Cancel = true;
            if (await ConfirmDiscardSettingsAsync()) { _allowClose = true; Close(); }
        };
        if (!App.IsVisualAudit) { _ = RefreshCatalogAsync(); _ = LoadNewsAsync(); }
        else SetStatus("", "");
    }

    private void ReleaseResources()
    {
        _gemTimer.Stop();
        (GemAtlas.Source as IDisposable)?.Dispose();
        GemAtlas.Source = null;
        _confirmationTimer.Stop();
        _presence.Dispose();
        _uiLifetime.Cancel();
        _gameLinkAlert?.Close();
        _headRequest?.Cancel(); _headRequest?.Dispose(); _headRequest = null;
        _newsTimer.Stop(); SettleNewsTransition();
        _video?.Dispose(); _video = null;
        TitleEmblem.Source = null;
        _liteEmblem?.Dispose(); _liteEmblem = null;
        _staffEmblem?.Dispose(); _staffEmblem = null;
        _smallEmblem?.Dispose(); _smallEmblem = null;
        foreach (var image in new[] { PlayerHead, HeroPosterImage, DestinyArtwork, LiteArtwork, StaffArtwork })
        {
            var source = image.Source as IDisposable;
            image.Source = null;
            source?.Dispose();
        }
        NewsImage.Source = null;
        foreach (var slide in _newsSlides) slide.Image.Dispose();
        _newsSlides = [];
        _heads.Dispose(); _newsFeed.Dispose(); _launcher.Dispose();
    }

    private void ExportVisualAudit()
    {
        var path = App.ExportPath!;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Visual target = WindowFrame;
        var size = new Size(Width, Height);
        if (App.ExportPage is "profile" or "manager" or "discord" or "accounts" or "add-account" or "repair" or "file-access" or "update" or "sessions" or "game-running-link" && _activeDialog?.Content is Control dialogSurface) { target = dialogSurface; size = dialogSurface.Bounds.Size; }
        if (App.ExportPage == "account-menu" && ProfileButton.ContextMenu is { } accounts) { target = accounts; size = accounts.Bounds.Size; }
        if (App.ExportPage == "game-menu" && GameOptionsButton.ContextMenu is { } menu) { target = menu; size = menu.Bounds.Size; }
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height)), new Vector(96, 96));
        bitmap.Render(target);
        bitmap.Save(path, PngBitmapEncoderOptions.Default);
        var textMetrics = target.GetVisualDescendants().OfType<TextBlock>().Where(item => item.IsEffectivelyVisible).Select(item =>
        {
            var point = item.TranslatePoint(default, target) ?? default;
            FontManager.Current.TryGetGlyphTypeface(new Typeface(item.FontFamily, item.FontStyle, item.FontWeight, item.FontStretch), out var glyph);
            return new { item.Text, font = item.FontFamily.ToString(), actualFont = glyph?.FamilyName, actualWeight = glyph?.Weight.ToString(), weight = item.FontWeight.ToString(), size = item.FontSize, x = point.X, y = point.Y, width = item.Bounds.Width, height = item.Bounds.Height };
        });
        File.WriteAllText(Path.ChangeExtension(path, ".text.json"), System.Text.Json.JsonSerializer.Serialize(textMetrics, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        var controls = new Control[] { HeroRegion, HeroMark, NewsCard, ProfileButton, LaunchPanel, PrimaryButton, GameOptionsButton, HomeNav, InstallationNav, SettingsNav, EditionGrid, SettingsView, InstallationContent, InstallDetailsPanel, InstallationActions, InstallPrimaryButton };
        var layout = controls.ToDictionary(control => control.Name ?? control.GetType().Name, control =>
        {
            var point = control.TranslatePoint(default, WindowFrame) ?? default;
            return new { x = point.X, y = point.Y, width = control.Bounds.Width, height = control.Bounds.Height };
        });
        File.WriteAllText(path + ".layout.json", System.Text.Json.JsonSerializer.Serialize(layout, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        if (App.ExportPage == "home") File.WriteAllText(path + ".poster.json", System.Text.Json.JsonSerializer.Serialize(new { bounds = HeroPosterImage.Bounds.ToString(), source = HeroPosterImage.Source?.Size.ToString() }));
        var primitives = WindowFrame.GetVisualDescendants().OfType<Control>()
            .Where(control => control is Thumb or RepeatButton or ScrollBar)
            .Select(control => { var p = control.TranslatePoint(default, WindowFrame) ?? default; return new { type = control.GetType().Name, control.Name, p.X, p.Y, width = control.Bounds.Width, height = control.Bounds.Height }; });
        File.WriteAllText(path + ".primitives.json", System.Text.Json.JsonSerializer.Serialize(primitives, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        _activeDialog?.Close();
    }

    private static Bitmap LoadBitmap(string asset, int? width = null)
    {
        using var stream = AssetLoader.Open(new Uri("avares://DestinyLauncher.Linux/Assets/" + asset));
        return width is { } target ? Bitmap.DecodeToWidth(stream, target, BitmapInterpolationMode.HighQuality) : new Bitmap(stream);
    }
    private Bitmap? EditionEmblem(PackEdition edition) => edition switch
    {
        PackEdition.DestinyLite => _liteEmblem,
        PackEdition.DestinyStaff => _staffEmblem,
        _ => _smallEmblem
    };

    private void LoadArtwork()
    {
        try { HeroPosterImage.Source = LoadBitmap("Video/reino-poster.jpg"); }
        catch (Exception ex) { LogVideoError("Póster: " + ex.Message); }
        try { _smallEmblem = LoadBitmap("Brand/destiny-emblem.png", 112); TitleEmblem.Source = _smallEmblem; }
        catch (Exception ex) { LogVideoError("Emblema: " + ex.Message); }
        _liteEmblem = LoadBitmap("Brand/destiny-lite.png", 112);
        _staffEmblem = LoadBitmap("Brand/destiny-staff.png", 112);
        DestinyArtwork.Source = LoadBitmap("Modpacks/destiny-v1.jpg", 600);
        LiteArtwork.Source = LoadBitmap("Modpacks/lite-v1.jpg", 600);
        StaffArtwork.Source = LoadBitmap("Modpacks/staff-v1.jpg", 600);
    }
    private void LogVideoError(string message)
    {
        try { File.AppendAllText(Path.Combine(_launcher.Paths.Logs, "interface.log"), $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}"); } catch { }
        if (!App.IsVisualAudit) SetStatus("Vídeo de fondo no disponible", message, true);
    }

    private void UpdateVideo()
    {
        UpdateGemPlayback();
        if (_uiLifetime.IsCancellationRequested || App.StaticPreview || App.IsVisualAudit) return;
        var action = VideoPlaybackPolicy.Select(_isBusy, IsVisible, IsActive, WindowState == WindowState.Minimized, _page == "home");
        if (action == VideoPlaybackAction.Release)
        {
            _video?.Dispose(); _video = null;
            return;
        }
        if (action == VideoPlaybackAction.Pause) { _video?.Pause(); return; }
        if (_video is null)
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Video", "reino-rayos-v6.mp4");
                if (File.Exists(path)) _video = new HeroVideoPlayer(HeroVideoImage, path, LogVideoError);
                else LogVideoError("No se encontró el vídeo de fondo.");
            }
            catch (Exception ex) { LogVideoError(ex.Message); }
        }
        else _video.Play();
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }
    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
    private void Home_Click(object? sender, RoutedEventArgs e) => ShowPage("home");
    private void Installation_Click(object? sender, RoutedEventArgs e) => ShowPage("installation");
    private void Settings_Click(object? sender, RoutedEventArgs e) => ShowPage("settings");
    private async void ShowPage(string page)
    {
        if (_page == page || (_isBusy && page != "home")) return;
        if (_page == "settings" && SettingsHaveChanges() && !await ConfirmDiscardSettingsAsync()) return;
        if (Confirmation.IsVisible) SetStatus("", "");
        _page = page;
        HomeView.IsVisible = page == "home";
        PageShade.IsVisible = !HomeView.IsVisible;
        InstallationView.IsVisible = page == "installation";
        SettingsView.IsVisible = page == "settings";
        UpdateStatusVisibility();
        HomeNav.Classes.Set("selected", page == "home");
        InstallationNav.Classes.Set("selected", page == "installation");
        SettingsNav.Classes.Set("selected", page == "settings");
        if (page == "settings") { LoadSettings(); SelectSettingsTab("Game"); }
        UpdateVideo();
        UpdateNewsPlayback();
        ApplyResponsiveLayout();
        UiMotion.Enter(page == "home" ? HomeView : page == "installation" ? InstallationView : SettingsView);
    }

    private void EditionArt_SizeChanged(object? sender, SizeChangedEventArgs args)
    {
        if (sender is not Canvas { Children: [Image { Source: { } source } image] } || source.Size.Width <= 0) return;
        var width = Math.Max(args.NewSize.Width, args.NewSize.Height * source.Size.Width / source.Size.Height);
        image.Width = width;
        image.Height = width * source.Size.Height / source.Size.Width;
        Canvas.SetLeft(image, (args.NewSize.Width - width) / 2);
    }

    private async void Sessions_Click(object? sender, RoutedEventArgs e)
    {
        if (!_isBusy && _activeDialog is null) await ShowSessionsAsync();
    }

    private void ApplyResponsiveLayout()
    {
        if (HeroMark is null) return;
        var narrow = Bounds.Width < 860;
        var compact = Bounds.Height < 560;
        var width = Math.Ceiling(Math.Max(Bounds.Width * 1.17, Bounds.Height * 16 / 9));
        HeroPosterImage.Width = HeroVideoImage.Width = width;
        HeroPosterImage.Height = HeroVideoImage.Height = Math.Ceiling(width * 9 / 16);
        HomeNav.Padding = InstallationNav.Padding = SettingsNav.Padding = new Thickness(narrow ? 12 : 20, 0);
        UpdateProfileWidth();
        ProfileLabel.FontSize = Bounds.Width < 730 ? 11 : 13;
        HomeView.Margin = new Thickness(narrow ? 28 : 52, 0, narrow ? 24 : 36, compact ? 8 : 22);
        var available = HomeView.Bounds.Height;
        LaunchPanel.Width = narrow ? 282 : 324;
        HeroMark.Height = Snap(Math.Clamp((available - 240) * .78, 58, 224));
        HeroMark.Margin = new Thickness(0, 0, 0, compact ? 12 : available < 480 ? 16 : 24);
        CommunityLinks.IsVisible = available >= 344;
        NewsCard.Width = narrow ? 258 : 298;
        NewsCard.Height = Snap(NewsCard.Width / 2.24);
        InstallationView.Margin = narrow || compact ? new Thickness(24, 14, 24, 14) : new Thickness(38, 24, 38, 24);
        SettingsView.Margin = narrow || compact ? new Thickness(20, 14, 20, 14) : new Thickness(32, 22, 32, 22);
        SettingsTabs.Width = Bounds.Width < 730 ? 158 : 184;
        UpdateEditionLayout();
    }

    private void UpdateEditionLayout()
    {
        if (EditionGrid is null) return;
        EditionGrid.ColumnDefinitions[3].Width = new GridLength(StaffButton.IsVisible ? 16 : 0);
        EditionGrid.ColumnDefinitions[4].Width = StaffButton.IsVisible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        var compact = EditionGrid.Bounds.Height < 190 || (StaffButton.IsVisible && Bounds.Width < 860);
        DestinyTitle.FontSize = LiteTitle.FontSize = StaffTitle.FontSize = compact ? 21 : 30;
        DestinyCaption.Margin = LiteCaption.Margin = StaffCaption.Margin = new Thickness(compact ? 14 : 24);
        DestinyCategory.IsVisible = LiteCategory.IsVisible = StaffCategory.IsVisible = EditionGrid.Bounds.Height > 162;
    }
    private double Snap(double value) => Math.Round(value * RenderScaling, MidpointRounding.ToEven) / RenderScaling;

    private void Destiny_Click(object? sender, RoutedEventArgs e) => Select(PackEdition.Destiny);
    private void Lite_Click(object? sender, RoutedEventArgs e) => Select(PackEdition.DestinyLite);
    private void Staff_Click(object? sender, RoutedEventArgs e)
    {
        if (_launcher.StaffVisible) Select(PackEdition.DestinyStaff);
    }
    private void Select(PackEdition edition)
    {
        if (_isBusy) return;
        try { _launcher.SelectEdition(edition); _catalogError = _launcher.CatalogErrors.GetValueOrDefault(edition); UpdateVersions(); UpdateReadyStatus(); }
        catch (Exception ex) { SetStatus("No se pudo cambiar la edición", ex.Message, true); }
    }
    private string InstancePath(PackEdition? edition = null) => _launcher.Paths.Instance((edition ?? _launcher.Settings.SelectedEdition) switch { PackEdition.DestinyLite => "destiny-lite", PackEdition.DestinyStaff => "destiny-staff", _ => "destiny" });
    private string InstalledVersion(PackEdition? edition = null) => _launcher.InstalledVersion(edition ?? _launcher.Settings.SelectedEdition);

    private void UpdateVersions()
    {
        var lite = _launcher.Settings.SelectedEdition == PackEdition.DestinyLite;
        var staff = _launcher.Settings.SelectedEdition == PackEdition.DestinyStaff;
        var destiny = !lite && !staff;
        EditionArtwork.Source = EditionEmblem(_launcher.Settings.SelectedEdition);
        EditionText.Text = staff ? "Destiny Staff" : lite ? "Destiny Lite" : "Destiny";
        InstallEdition.Text = EditionText.Text;
        var fullVersion = InstalledVersion(PackEdition.Destiny);
        var liteVersion = InstalledVersion(PackEdition.DestinyLite);
        var staffVersion = InstalledVersion(PackEdition.DestinyStaff);
        var current = staff ? staffVersion : lite ? liteVersion : fullVersion;
        var latest = _catalog.TryGetValue(_launcher.Settings.SelectedEdition, out var item) ? item.Version : _checkingCatalog ? "Consultando…" : "No disponible";
        InstallInstalledVersion.Text = string.IsNullOrEmpty(current) ? "No instalado" : current;
        InstallLatestVersion.Text = latest;
        var presentation = LauncherPresentation.Describe(current, item?.Check, _checkingCatalog, CatalogMessage, false,
            LinuxLauncherService.CanPlayInstalled(_catalogError));
        PackStateText.Text = presentation.State;
        PackStateText.Foreground = Brush(presentation.Tone == "Success" ? "#8EE0B7" : "#FFCE7F");
        VersionText.Text = $"Minecraft {item?.MinecraftVersion ?? _launcher.Settings.MinecraftVersion} · Fabric";
        var versions = string.IsNullOrEmpty(current) ? item?.Version
            : item is null || item.Version == current ? current : $"{current} → {item.Version}";
        VersionSummary.Text = string.IsNullOrEmpty(versions) ? "" : $"·   {versions}";
        InstallSummary.IsVisible = !_isBusy && !Confirmation.IsVisible;
        ManageInstallations.IsEnabled = DiscordAccessButton.IsEnabled = !_isBusy && !_checkingCatalog;
        ToolTip.SetTip(VersionSummary, versions);
        EditionSelector.IsEnabled = !_isBusy;
        PrimaryLabel.Text = InstallPrimaryLabel.Text = _isBusy ? "PREPARANDO…" : presentation.Action;
        PrimaryIcon.IsVisible = !_isBusy && !_checkingCatalog;
        PrimaryIcon.Data = Geometry.Parse(PrimaryLabel.Text == "JUGAR" ? "M1 0 L17 9 L1 18 Z" : "M7 0 H11 V8 H16 L9 15 L2 8 H7Z M0 16H18V18H0Z");
        PrimaryButton.IsEnabled = InstallPrimaryButton.IsEnabled = GameOptionsButton.IsEnabled = !_isBusy && !_checkingCatalog;
        InstallationPathText.Text = _launcher.Paths.GameDirectory;
        ToolTip.SetTip(InstallationPathText, InstallationPathText.Text);
        OpenInstallationFolderButton.IsEnabled = !_isBusy && Directory.Exists(_launcher.Paths.GameDirectory);
        DestinyButton.Classes.Set("selected", destiny); LiteButton.Classes.Set("selected", lite); StaffButton.Classes.Set("selected", staff);
        StaffButton.IsVisible = _launcher.StaffVisible;
        UpdateEditionLayout();
        StaffLock.IsVisible = StaffButton.IsVisible && !_launcher.StaffAllowed;
        HomeStaffLock.IsVisible = staff && StaffLock.IsVisible;
        ToolTip.SetTip(StaffButton, StaffLock.IsVisible ? StaffLaunch.LockedHint : null);
        ToolTip.SetTip(HomeStaffLock, HomeStaffLock.IsVisible ? StaffLaunch.LockedHint : null);
        DestinyTick.IsVisible = DestinyAccent.IsVisible = destiny;
        LiteTick.IsVisible = LiteAccent.IsVisible = lite;
        StaffTick.IsVisible = StaffAccent.IsVisible = staff;
        DestinyArtwork.Opacity = destiny ? 1 : .8; LiteArtwork.Opacity = lite ? 1 : .8; StaffArtwork.Opacity = staff ? 1 : .8;
        DestinyState.Foreground = destiny ? GoldLetter : Brush("#BDC2CD"); LiteState.Foreground = lite ? GoldLetter : Brush("#BDC2CD"); StaffState.Foreground = staff ? GoldLetter : Brush("#BDC2CD");
        DestinyRing.Background = Brush(destiny ? "#F3D176" : "#A010110E"); LiteRing.Background = Brush(lite ? "#F3D176" : "#A010110E"); StaffRing.Background = Brush(staff ? "#F3D176" : "#A010110E");
        DestinyRing.BorderBrush = Brush(destiny ? "#F3D176" : "#B0C6B68E"); LiteRing.BorderBrush = Brush(lite ? "#F3D176" : "#B0C6B68E"); StaffRing.BorderBrush = Brush(staff ? "#F3D176" : "#B0C6B68E");
        static string Caption(string version) => string.IsNullOrEmpty(version) ? "Sin instalar" : "Instalada · " + version;
        DestinyState.Text = Caption(fullVersion);
        LiteState.Text = Caption(liteVersion);
        StaffState.Text = Caption(staffVersion);
    }

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await RefreshCatalogAsync();
    private async Task RefreshCatalogAsync()
    {
        if (_checkingCatalog || _uiLifetime.IsCancellationRequested) return;
        _checkingCatalog = true; _catalogError = null;
        SetStatus("", "");
        Progress.IsVisible = Progress.IsIndeterminate = true;
        RetryCheckButton.IsVisible = false;
        UpdateVersions();
        try
        {
            if (!_discordChecked && !App.IsVisualAudit) await RefreshDiscordAsync();
            _catalog = (await _launcher.RefreshCatalogAsync(_uiLifetime.Token)).ToDictionary(entry => entry.Edition);
            _catalogError = _launcher.CatalogErrors.GetValueOrDefault(_launcher.Settings.SelectedEdition);
        }
        catch (OperationCanceledException) when (_uiLifetime.IsCancellationRequested) { }
        catch (Exception ex) { _catalogError = ex; }
        finally
        {
            _checkingCatalog = false; Progress.IsVisible = false;
            if (!_uiLifetime.IsCancellationRequested) { UpdateVersions(); UpdateReadyStatus(); }
        }
    }
    private void UpdateReadyStatus()
    {
        RetryCheckButton.IsVisible = _catalogError is not null;
        if (CatalogMessage is { } error) SetStatus("No se pudo comprobar el modpack", error, true);
        else SetStatus("", "");
    }

    private async void Install_Click(object? sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (_launcher.Settings.SelectedEdition == PackEdition.DestinyStaff)
        {
            await RefreshDiscordAsync();
            if (!_launcher.StaffAllowed)
            {
                await InformAsync("Autorización de Discord", StaffLaunch.Denial(_discord.Access != null, _discord.HasCredentialMarker));
                return;
            }
            if (_isBusy || _launcher.Settings.SelectedEdition != PackEdition.DestinyStaff) return;
        }
        if (_page == "home" && string.IsNullOrEmpty(InstalledVersion())) { ShowPage("installation"); return; }
        if (_catalogError is not null && (string.IsNullOrEmpty(InstalledVersion()) || !LinuxLauncherService.CanPlayInstalled(_catalogError))) { await RefreshCatalogAsync(); return; }
        var installOnly = LauncherPresentation.NeedsInstall(InstalledVersion(), _catalog.GetValueOrDefault(_launcher.Settings.SelectedEdition)?.Check);
        ShowPage("home");
        await LaunchAsync(installOnly);
    }
    private async Task LaunchAsync(bool installOnly)
    {
        if (_isBusy) return;
        var signedIn = !string.IsNullOrWhiteSpace(_launcher.Settings.MicrosoftAccountId);
        if (!installOnly && !signedIn && !LauncherConfig.ValidPlayerName(_launcher.Settings.PlayerName))
        {
            await ShowProfileDialogAsync(); return;
        }
        SetBusy(true, "Preparando el modpack y Java…");
        _launchDownload = new LaunchDownloadInfo(installOnly);
        RenderLaunchSteps(_launchDownload.Steps);
        var sessions = new LocalSessions(_launcher.Paths);
        var attempt = installOnly ? null : sessions.Begin(_launcher.Settings, EditionText.Text ?? "Destiny");
        var result = "Error de arranque";
        int? recordedExit = null;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_uiLifetime.Token);
        using var presenceStop = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
        var progress = BeginControl(cancellation);
        ProfileConfigurationAccessException? fileAccessError = null;
        var gameStarted = false;
        try
        {
            if (attempt is null)
            {
                var edition = _launcher.Settings.SelectedEdition;
                var fresh = string.IsNullOrEmpty(InstalledVersion());
                var manifest = await _launcher.InstallGameAsync(edition, progress, cancellation.Token);
                _catalog = new Dictionary<PackEdition, PackCatalogEntry>(_catalog)
                {
                    [edition] = new(edition, EditionText.Text ?? "Destiny", manifest.Version, manifest.MinecraftVersion, manifest.JavaVersion)
                        { Check = new PackUpdateCheck(manifest, [], [], []) }
                };
                _catalogError = null;
                SetStatus(fresh ? "Instalación completada" : "Modpack actualizado", "Pulsa Jugar cuando quieras empezar.");
                return;
            }
            var presenceReady = _presence.BeginPlayAsync(_launcher.Paths, _launcher.Settings.DiscordRichPresence, presenceStop.Token);
            await presenceReady;
            cancellation.Token.ThrowIfCancellationRequested();
            using var session = signedIn
                ? await _launcher.LaunchMicrosoftAsync(_launcher.Settings.SelectedEdition, progress, cancellation.Token)
                : await _launcher.LaunchOfflineAsync(_launcher.Settings.SelectedEdition, _launcher.Settings.PlayerName, progress, cancellation.Token);
            try
            {
                PauseDownloadButton.IsVisible = false;
                PrimaryLabel.Text = "INICIANDO…";
                SetStatus("Iniciando Minecraft", "");
                Progress.IsIndeterminate = true;
                var ready = await LinuxGameWindow.WaitAsync(session.Process, _launcher.Settings.WindowMode, _launcher.Paths.GameDirectory, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                LaunchSteps.IsVisible = Progress.IsVisible = false;
                if (!session.Process.HasExited && ready)
                {
                    gameStarted = _gameRunning = true;
                    CancelDownloadButton.IsVisible = false;
                    attempt.GameStarted();
                    PrimaryLabel.Text = "EN PARTIDA";
                    SetStatus("Minecraft se está ejecutando", "");
                    var rules = _presence.Rules(_launcher.Paths);
                    SetPresence(rules.Game);
                    session.ObservePresence(rules, SetPresence);
                    Hide();
                }
                else if (!session.Process.HasExited)
                {
                    PrimaryLabel.Text = "SIN VENTANA";
                    SetStatus("Minecraft sigue iniciando", "El juego todavía no ha mostrado una ventana.", true);
                }
                await session.Process.WaitForExitAsync(ready ? _uiLifetime.Token : cancellation.Token);
            }
            catch when (!gameStarted)
            {
                try { await MinecraftGameSession.StopStartupAsync(session.Process); }
                catch (Exception) when (!session.Process.HasExited)
                {
                    SetStatus("No se pudo detener Minecraft", "Cierra la ventana del juego para continuar.", true);
                    await session.Process.WaitForExitAsync();
                }
                throw;
            }
            finally
            {
                attempt.GameClock?.Stop();
                if (!session.Process.HasExited) await session.Process.WaitForExitAsync();
                await session.CompleteAsync(aborted: !gameStarted && cancellation.IsCancellationRequested);
            }
            recordedExit = session.Process.ExitCode;
            result = attempt.GameClock is null ? "Error de arranque" : recordedExit == 0 ? "Completado" : "Cerrado con error";
            SetStatus(session.Process.ExitCode == 0 ? "" : $"Minecraft terminó con código {session.Process.ExitCode}.", "", session.Process.ExitCode != 0);
        }
        catch (OperationCanceledException) when (_uiLifetime.IsCancellationRequested) { result = "Interrumpido"; }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { result = "Cancelado"; SetStatus(installOnly ? "Instalación cancelada" : "Inicio cancelado", "Puedes volver a intentarlo cuando quieras."); }
        catch (Exception ex)
        {
            SetStatus(installOnly ? "No se pudo completar la instalación" : "No se pudo iniciar Minecraft", ex.Message, true);
            if (!gameStarted && ex is ProfileConfigurationAccessException access) fileAccessError = access;
        }
        finally
        {
            presenceStop.Cancel();
            _gameRunning = false;
            _gameLinkAlert?.Close();
            if (attempt is not null) sessions.Finish(attempt, result, recordedExit);
            _packCancellation = null;
            if (!_uiLifetime.IsCancellationRequested)
            {
                SetPresence();
                if (!IsVisible) { WindowState = WindowState.Normal; Show(); Activate(); }
                SetBusy(false);
            }
        }
        if (!_uiLifetime.IsCancellationRequested && fileAccessError is not null) await ShowFileAccessFailureAsync(fileAccessError);
    }

    private void SettingsTab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tab }) SelectSettingsTab(tab);
    }

    private void SelectSettingsTab(string tab)
    {
        GameTab.Classes.Set("selected", GameSettings.IsVisible = tab == "Game");
        PerformanceTab.Classes.Set("selected", PerformanceSettings.IsVisible = tab == "Performance");
        AccountsTab.Classes.Set("selected", AccountSettings.IsVisible = tab == "Accounts");
        SettingsScroll.ScrollToHome();
    }

    private void LoadEditionSettings()
    {
        var settings = _launcher.Settings;
        SettingsEdition.Text = $"{EditionText.Text}   ·   Minecraft {settings.MinecraftVersion}";
        InstallDirectorySuffix.Text = Path.DirectorySeparatorChar + Path.GetFileName(InstancePath());
        ToolTip.SetTip(InstallDirectorySuffix, InstallDirectorySuffix.Text);
        DownloadMapToggle.IsChecked = settings.DownloadsMap(settings.SelectedEdition);
        if (_page == "settings")
        {
            var bytes = DataPackageService.InstalledBytes(_launcher.Paths.GameDirectory);
            MapHint.Text = (bytes > 0 ? $"El mapa ocupa {bytes / 1_048_576d:0} MB en este equipo" : "El tamaño depende del mundo")
                + ". Sin él, el juego lo genera poco a poco.";
        }
    }

    private void LoadSettings()
    {
        _settingsLoaded = false;
        var settings = _launcher.Settings;
        RefreshDiscordStatus();
        _installationFolderName = LauncherPaths.InstallationFolderName(settings.InstallDirectory);
        InstallDirectory.Text = LauncherPaths.InstallationBaseDirectory(settings.InstallDirectory);
        LoadEditionSettings();
        RamSlider.Maximum = Math.Max(1, MemoryPolicy.System.MaximumGb);
        RamHint.Text = $"Puedes asignar entre 1 y {RamSlider.Maximum:0} GB de RAM en este equipo.";
        RamSlider.Value = Math.Clamp(settings.RamGb, 1, RamSlider.Maximum);
        RamValue.Text = ((int)RamSlider.Value).ToString();
        RamWarningTitle.Text = MemoryPolicy.HighAllocationTitle;
        RamWarningBody.Text = MemoryPolicy.HighAllocationHint;
        RamWarning.IsVisible = MemoryPolicy.System.IsHighAllocation(settings.RamGb);
        JavaArguments.Text = settings.JavaArguments;
        MultiAccountToggle.IsChecked = settings.MultiAccountEnabled;
        AutoJoinToggle.IsChecked = settings.AutoJoinServer;
        BetaUpdatesToggle.IsChecked = settings.BetaUpdates;
        IntroSoundToggle.IsChecked = settings.IntroSoundEnabled;
        DiscordPresenceToggle.IsChecked = settings.DiscordRichPresence;
        GameWidth.Text = settings.GameWidth.ToString(); GameHeight.Text = settings.GameHeight.ToString();
        _windowMode = settings.WindowMode;
        UpdateWindowMode(); SettingsValidation.IsVisible = false;
        _settingsLoaded = true;
    }
    private bool SettingsHaveChanges()
    {
        if (!_settingsLoaded) return false;
        var settings = _launcher.Settings;
        return InstallDirectory.Text != LauncherPaths.InstallationBaseDirectory(settings.InstallDirectory)
            || RamValue.Text != settings.RamGb.ToString() || JavaArguments.Text != settings.JavaArguments
            || (MultiAccountToggle.IsChecked == true) != settings.MultiAccountEnabled || (AutoJoinToggle.IsChecked == true) != settings.AutoJoinServer
            || (DownloadMapToggle.IsChecked == true) != settings.DownloadsMap(settings.SelectedEdition)
            || (BetaUpdatesToggle.IsChecked == true) != settings.BetaUpdates
            || (IntroSoundToggle.IsChecked == true) != settings.IntroSoundEnabled
            || (DiscordPresenceToggle.IsChecked == true) != settings.DiscordRichPresence
            || _windowMode != settings.WindowMode || GameWidth.Text != settings.GameWidth.ToString() || GameHeight.Text != settings.GameHeight.ToString();
    }
    private void WindowMode_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string mode } && Enum.TryParse<GameWindowMode>(mode, out var value)) { _windowMode = value; UpdateWindowMode(); }
    }
    private void UpdateWindowMode()
    {
        WindowedMode.Classes.Set("selected", _windowMode == GameWindowMode.Windowed);
        MaximizedMode.Classes.Set("selected", _windowMode == GameWindowMode.Maximized);
        FullscreenMode.Classes.Set("selected", _windowMode == GameWindowMode.Fullscreen);
        GameWidth.IsEnabled = GameHeight.IsEnabled = _windowMode == GameWindowMode.Windowed;
    }
    private void RamSlider_Changed(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_settingsLoaded || _syncingRam) return;
        _syncingRam = true; RamValue.Text = ((int)Math.Round(e.NewValue)).ToString(); _syncingRam = false;
    }
    private void RamValue_Changed(object? sender, TextChangedEventArgs e)
    {
        if (!_settingsLoaded) return;
        var valid = int.TryParse(RamValue.Text, out var value);
        RamWarning.IsVisible = valid && MemoryPolicy.System.IsHighAllocation(value);
        if (SettingsValidation.Text == MemoryPolicy.System.Warning) SettingsValidation.IsVisible = false;
        if (_syncingRam || !valid) return;
        _syncingRam = true; RamSlider.Value = Math.Clamp(value, 1, RamSlider.Maximum); _syncingRam = false;
        SettingsValidation.IsVisible = value > MemoryPolicy.System.MaximumGb;
        if (SettingsValidation.IsVisible) SettingsValidation.Text = MemoryPolicy.System.Warning;
    }
    private void ResetJava_Click(object? sender, RoutedEventArgs e) => JavaArguments.Text = LauncherConfig.DefaultJavaArguments;
    private void SaveSettings_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var path = (InstallDirectory.Text ?? "").Trim();
            if (!Path.IsPathFullyQualified(path)) throw new InvalidOperationException("Elige una ruta completa para la instalación.");
            if (!int.TryParse(RamValue.Text, out var ram) || ram < 1) throw new InvalidOperationException("Introduce una cantidad de RAM válida en GB.");
            if (ram > MemoryPolicy.System.MaximumGb) throw new InvalidOperationException(MemoryPolicy.System.Warning);
            if (!int.TryParse(GameWidth.Text, out var width) || width is < 640 or > 7680) throw new InvalidOperationException("El ancho debe estar entre 640 y 7680 píxeles.");
            if (!int.TryParse(GameHeight.Text, out var height) || height is < 360 or > 4320) throw new InvalidOperationException("El alto debe estar entre 360 y 4320 píxeles.");
            DestinyLauncher.Services.JavaArguments.ValidateMemoryOverrides(JavaArguments.Text ?? "");
            var settings = _launcher.CopySettings();
            if ((DownloadMapToggle.IsChecked == true) != settings.DownloadsMap(settings.SelectedEdition))
                settings.DownloadMapPackages[settings.SelectedEdition] = DownloadMapToggle.IsChecked == true;
            settings.InstallDirectory = Path.Combine(Path.GetFullPath(path), _installationFolderName);
            settings.RamGb = ram; settings.JavaArguments = JavaArguments.Text ?? "";
            settings.MultiAccountEnabled = MultiAccountToggle.IsChecked == true; settings.AutoJoinServer = AutoJoinToggle.IsChecked == true;
            settings.BetaUpdates = BetaUpdatesToggle.IsChecked == true;
            settings.IntroSoundEnabled = IntroSoundToggle.IsChecked == true;
            settings.DiscordRichPresence = DiscordPresenceToggle.IsChecked == true;
            settings.WindowMode = _windowMode; settings.GameWidth = width; settings.GameHeight = height;
            _launcher.ApplySettings(settings);
            SetPresence();
            SettingsValidation.IsVisible = false; UpdateVersions(); LoadSettings(); ShowPage("home"); RefreshProfile();
            SetStatus("Ajustes guardados", "Se aplicarán a la próxima partida.");
            StatusDot.Fill = Brush("#8EE0B7");
        }
        catch (Exception ex) { SettingsValidation.Text = ex.Message; SettingsValidation.IsVisible = true; }
    }
    private async void BrowseInstallDirectory_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Carpeta de instalación", AllowMultiple = false });
        if (folders.Count > 0 && folders[0].Path.IsFile) InstallDirectory.Text = folders[0].Path.LocalPath;
    }

    private void OpenInstallationFolder_Click(object? sender, RoutedEventArgs e) { if (Directory.Exists(_launcher.Paths.GameDirectory)) OpenPath(_launcher.Paths.GameDirectory); }
    private void Social_Click(object? sender, RoutedEventArgs e) { if (sender is Button { Tag: string url }) OpenPath(url); }
    private void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { SetStatus("No se pudo abrir el enlace o la carpeta", ex.Message, true); }
    }
    private void SetBusy(bool busy, string? message = null)
    {
        _isBusy = busy; Progress.IsVisible = Progress.IsIndeterminate = busy;
        HistoryButton.IsEnabled = ProfileButton.IsEnabled = SettingsNav.IsEnabled = InstallationNav.IsEnabled = !busy;
        if (!busy)
        {
            _control = null;
            PauseDownloadButton.IsVisible = CancelDownloadButton.IsVisible = LaunchSteps.IsVisible = false;
            _launchDownload = null;
            TryOpenPendingSection();
        }
        UpdateVersions();
        DestinyButton.IsEnabled = LiteButton.IsEnabled = StaffButton.IsEnabled = !busy;
        UpdateVideo();
        UpdateNewsPlayback();
        if (message is not null) SetStatus(message, "");
        else UpdateStatusVisibility();
    }
    private void SetDownloadProgress((string status, double value) update)
    {
        if (!_isBusy || _uiLifetime.IsCancellationRequested || _packCancellation?.IsCancellationRequested == true) return;
        if (_gameRunning || _control?.IsPaused == true) return;
        _lastTransfer = update;
        PrimaryLabel.Text = LauncherPresentation.ProgressAction(update.status);
        PauseDownloadButton.IsVisible = _control != null && update.status.StartsWith("Descargando ", StringComparison.Ordinal) && update.status.Contains(" bytes");
        var value = LauncherPresentation.Progress(update.status, update.value);
        Progress.IsIndeterminate = value is null;
        if (value is double ratio) Progress.Value = ratio;
        var detail = _launchDownload?.Update(update.status) ?? "";
        if (_launchDownload is { } stages) RenderLaunchSteps(stages.Steps);
        if (update.status != LaunchDownloadInfo.MapSkipped) SetStatus(LauncherPresentation.ProgressStatus(update.status), detail);
    }
    private LaunchControl BeginControl(CancellationTokenSource cancellation)
    {
        _packCancellation = cancellation;
        CancelDownloadButton.IsVisible = CancelDownloadButton.IsEnabled = true;
        PauseDownloadButton.Content = "Pausar";
        PauseDownloadButton.IsVisible = false;
        return _control = new LaunchControl(update =>
        {
            if (_packCancellation == cancellation) SetDownloadProgress(update);
        }, async bytes => !await Dispatcher.UIThread.InvokeAsync(() => ConfirmAsync("Descarga cancelada",
            LaunchControl.CleanupMessage(bytes), "Eliminar", "Conservar")));
    }

    private void PauseDownload_Click(object? sender, RoutedEventArgs e)
    {
        if (_control is not { } control || _packCancellation?.IsCancellationRequested != false) return;
        if (control.IsPaused)
        {
            control.Resume();
            PauseDownloadButton.Content = "Pausar";
            SetDownloadProgress(control.Latest);
        }
        else
        {
            control.Pause(_lastTransfer);
            if (_launchDownload is { } stages)
            {
                stages.Pause();
                RenderLaunchSteps(stages.Steps);
            }
            PauseDownloadButton.Content = "Reanudar";
            PrimaryLabel.Text = "EN PAUSA";
            SetStatus("Descarga en pausa", LauncherPresentation.ProgressStatus(_lastTransfer.status));
        }
    }
    private void CancelDownload_Click(object? sender, RoutedEventArgs e)
    {
        if (_packCancellation is not { IsCancellationRequested: false } cancellation) return;
        CancelDownloadButton.IsEnabled = PauseDownloadButton.IsVisible = false;
        LaunchSteps.IsVisible = false;
        PrimaryLabel.Text = "CANCELANDO…";
        SetStatus("Cancelando…", "Esperando a que termine la limpieza.");
        cancellation.Cancel();
    }
    private void UpdateStatusVisibility()
    {
        _confirmationTimer.Stop();
        var hasMessage = !string.IsNullOrEmpty(StatusText.Text) || !string.IsNullOrEmpty(StatusDetail.Text);
        StatusFooter.IsVisible = _page != "settings" && (_isBusy || (_warning && hasMessage));
        Confirmation.IsVisible = _page == "home" && !_isBusy && !_warning && hasMessage;
        InstallSummary.IsVisible = !_isBusy && !Confirmation.IsVisible;
        if (!Confirmation.IsVisible) return;
        Confirmation.Text = StatusText.Text;
        ToolTip.SetTip(Confirmation, string.IsNullOrEmpty(StatusDetail.Text) ? StatusText.Text : StatusDetail.Text);
        _confirmationTimer.Start();
    }


    private void SetStatus(string title, string detail, bool warning = false)
    {
        _warning = warning;
        StatusText.Text = title; StatusDetail.Text = detail;
        StatusDetail.IsVisible = !string.IsNullOrEmpty(detail);
        StatusDot.Fill = Brush(warning ? "#D7B779" : "#DFB750");
        UpdateStatusVisibility();
    }
    private IBrush GoldLetter => (IBrush)this.FindResource("GoldLetter")!;
    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));
}


