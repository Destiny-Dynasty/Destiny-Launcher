using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

namespace DestinyLauncher;

internal static class DialogChrome
{
    internal static void Create(Window owner, string title, UIElement body, double width, double height, string? headingGlyph = null)
    {
        owner.Title = title;
        owner.Width = Math.Min(width, SystemParameters.WorkArea.Width - 24);
        owner.Height = Math.Min(height, SystemParameters.WorkArea.Height - 24);
        owner.WindowStyle = WindowStyle.None;
        owner.ResizeMode = ResizeMode.NoResize;
        owner.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        owner.Background = (Brush)Application.Current.FindResource("Canvas");
        owner.Foreground = (Brush)Application.Current.FindResource("Ink");
        owner.ShowInTaskbar = false;
        owner.UseLayoutRounding = true;
        var headerHeight = headingGlyph is null ? 48 : 51;
        WindowChrome.SetWindowChrome(owner, new WindowChrome { CaptionHeight = headerHeight, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        var frame = new Border { CornerRadius = new CornerRadius(14), Background = new LinearGradientBrush(Color.FromRgb(30, 34, 44), Color.FromRgb(13, 16, 22), 65), BorderBrush = (Brush)Application.Current.FindResource("GoldDim"), BorderThickness = new Thickness(1) };
        var surface = new Grid();
        var grain = new Border { Opacity = .04, IsHitTestVisible = false, Background = new ImageBrush(new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/DestinyLauncher;component/Assets/experiment/obsidian-gold-v1/obsidian-texture.png"))) { Stretch = Stretch.UniformToFill } };
        surface.Children.Add(grain);
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(headerHeight) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var bar = new Grid { Background = Brushes.Transparent };
        bar.Children.Add(new TextBlock { Text = title, FontFamily = new FontFamily("Georgia"), FontSize = headingGlyph is null ? 18 : 25,
            Margin = new Thickness(headingGlyph is null ? 24 : 73, 0, 55, 0), VerticalAlignment = VerticalAlignment.Center });
        if (headingGlyph is not null)
            bar.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(headingGlyph), Stroke = ProfileDialog.ResourceBrush("GoldBright"),
                StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Width = 24, Height = 24, Stretch = Stretch.Uniform, Margin = new Thickness(32, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        var close = new Button { Style = (Style)Application.Current.FindResource("CloseControl"), Content = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L14,14 M14,0 L0,14"), Stroke = ProfileDialog.ResourceBrush("Muted"), StrokeThickness = 1.4, Width = 14, Height = 14, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round }, Margin = new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Cerrar" };
        AutomationProperties.SetName(close, "Cerrar diálogo");
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        close.Click += (_, _) => owner.Close();
        bar.Children.Add(close);
        layout.Children.Add(bar);
        Grid.SetRow(body, 1);
        layout.Children.Add(body);
        surface.Children.Add(layout);
        surface.SizeChanged += (_, _) => surface.Clip = new RectangleGeometry(new Rect(0, 0, surface.ActualWidth, surface.ActualHeight), 13, 13);
        frame.Child = surface;
        DialogWindowCorners.Attach(owner);
        DialogBackdrop.Attach(owner);
        var divider = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 0), Background = new LinearGradientBrush(Colors.Transparent, Color.FromArgb(100, 198, 163, 98), 0) };
        bar.Children.Add(divider);
        owner.Content = frame;
        owner.Loaded += (_, _) => UiMotion.Enter(body as FrameworkElement ?? frame);
        owner.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { owner.Close(); e.Handled = true; } };
    }
}

public sealed class ProfileDialog : Window
{
    private readonly ProfileEditor _editor;
    public string PlayerName => _editor.PlayerName;
    internal bool MicrosoftLoginRequested { get; private set; }

    public ProfileDialog(string current, bool allowMicrosoft = false, ImageSource? portrait = null)
    {
        _editor = new ProfileEditor(current, portrait, allowMicrosoft);
        _editor.Cancel.Click += (_, _) => Close();
        _editor.Save.Click += (_, _) => { if (LauncherConfig.ValidPlayerName(PlayerName)) DialogResult = true; };
        _editor.Microsoft.Click += (_, _) => { MicrosoftLoginRequested = true; DialogResult = false; };
        var scroll = new ScrollViewer { Content = _editor, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        MaxHeight = SystemParameters.WorkArea.Height - 24;
        DialogChrome.Create(this, "Tu perfil", scroll, 460, MaxHeight, ProfilePreview.Glyph);
        // Measure the chrome and form together. Short displays keep the scrollable viewport.
        var frame = (FrameworkElement)Content;
        frame.Measure(new Size(Width, double.PositiveInfinity));
        Height = Math.Min(MaxHeight, Math.Ceiling(frame.DesiredSize.Height));
        Loaded += (_, _) => { _editor.NameInput.Focus(); _editor.NameInput.SelectAll(); };
    }

    internal static Brush ResourceBrush(string key) => (Brush)Application.Current.FindResource(key);
    internal static Button DialogButton(string label, bool primary) => new()
    {
        Style = (Style)Application.Current.FindResource(primary ? "GoldButton" : "DialogQuietButton"),
        Content = label, MinWidth = 108, Height = 40, Padding = new Thickness(16, 8, 16, 8)
    };
}

internal static class LauncherDialog
{
    internal static bool Confirm(Window owner, string title, string message, string accept, string cancel) => Show(owner, title, message, accept, cancel);
    internal static void Inform(Window owner, string title, string message) => Show(owner, title, message, "Entendido", null);
    private static bool Show(Window owner, string title, string message, string accept, string? cancel)
    {
        var dialog = new Window { Owner = owner };
        var body = new StackPanel { Margin = new Thickness(24, 22, 24, 24) };
        body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = ProfileDialog.ResourceBrush("Muted"), FontSize = 13 });
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        if (cancel is not null)
        {
            var back = ProfileDialog.DialogButton(cancel, false); back.Margin = new Thickness(0, 0, 10, 0); back.IsDefault = true; back.IsCancel = true; back.Click += (_, _) => dialog.Close(); actions.Children.Add(back);
        }
        var proceed = ProfileDialog.DialogButton(accept, true); proceed.IsDefault = cancel is null; proceed.Click += (_, _) => dialog.DialogResult = true; actions.Children.Add(proceed);
        body.Children.Add(actions);
        DialogChrome.Create(dialog, title, body, 470, 230);
        return dialog.ShowDialog() == true;
    }
}

public sealed class SettingsPage : UserControl
{
    private readonly LauncherConfig _source;
    private readonly TextBox _installDirectory;
    private readonly TextBox _ramValue;
    private readonly Slider _ramSlider;
    private readonly TextBox _javaArguments;
    private readonly CheckBox _multiAccount;
    private readonly CheckBox _autoJoin;
    private readonly CheckBox _betaUpdates;
    private readonly CheckBox _introSound;
    private readonly CheckBox _discordPresence;
    private readonly CheckBox _downloadMap;
    private readonly RadioButton _windowed;
    private readonly RadioButton _maximized;
    private readonly RadioButton _fullscreen;
    private readonly TextBox _gameWidth;
    private readonly TextBox _gameHeight;
    private GameWindowMode SelectedWindowMode => _fullscreen.IsChecked == true ? GameWindowMode.Fullscreen : _maximized.IsChecked == true ? GameWindowMode.Maximized : GameWindowMode.Windowed;
    private readonly string _installationFolderName;
    private readonly string _originalBaseDirectory;
    private bool _syncingRam;
    private bool _saved;
    public bool HasChanges => !_saved && (_installDirectory.Text != _originalBaseDirectory || _ramValue.Text != _source.RamGb.ToString()
        || _javaArguments.Text != _source.JavaArguments || (_multiAccount.IsChecked == true) != _source.MultiAccountEnabled
        || (_betaUpdates.IsChecked == true) != _source.BetaUpdates
        || (_introSound.IsChecked == true) != _source.IntroSoundEnabled
        || (_autoJoin.IsChecked == true) != _source.AutoJoinServer || (_downloadMap.IsChecked == true) != _source.DownloadsMap(_source.SelectedEdition)
        || (_discordPresence.IsChecked == true) != _source.DiscordRichPresence
        || SelectedWindowMode != _source.WindowMode
        || _gameWidth.Text != _source.GameWidth.ToString() || _gameHeight.Text != _source.GameHeight.ToString());
    public Action? BackRequested { get; set; }
    public Func<LauncherConfig, Task>? SaveRequested { get; set; }
    internal void MarkSaved() => _saved = true;

    public SettingsPage(LauncherConfig source, Func<Task>? manageDiscord = null, Func<string>? discordStatus = null, Func<bool>? discordLinked = null,
        Func<long>? mapBytes = null)
    {
        _source = source;
        _installationFolderName = LauncherPaths.InstallationFolderName(source.InstallDirectory);
        _originalBaseDirectory = LauncherPaths.InstallationBaseDirectory(source.InstallDirectory);
        TextBlock? validation = null;
        var layout = new Grid { Margin = new Thickness(32, 22, 32, 22) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new Grid { Margin = new Thickness(0, 0, 0, 20) };
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.Children.Add(new TextBlock { Text = "Ajustes", FontFamily = (FontFamily)Application.Current.FindResource("DisplayFont"), FontSize = 30 });
        var edition = source.SelectedEdition switch
        {
            PackEdition.DestinyLite => source.DestinyLite,
            PackEdition.DestinyStaff => source.DestinyStaff,
            _ => source.Destiny
        };
        var currentPack = new TextBlock
        {
            Text = $"{edition.Name}   ·   Minecraft {source.MinecraftVersion}", Foreground = ProfileDialog.ResourceBrush("GoldLetter"),
            VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold
        };
        Grid.SetColumn(currentPack, 1);
        heading.Children.Add(currentPack);
        _multiAccount = new CheckBox { IsChecked = source.MultiAccountEnabled, Style = (Style)Application.Current.FindResource("AccountToggle") };
        AutomationProperties.SetName(_multiAccount, "Multicuentas"); AutomationProperties.SetAutomationId(_multiAccount, "MultiAccountToggle");
        layout.Children.Add(heading);
        var discord = Card();
        var discordBody = new Grid();
        discordBody.ColumnDefinitions.Add(new ColumnDefinition()); discordBody.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var discordInfo = new StackPanel(); discordInfo.Children.Add(Title("Discord"));
        var discordState = Help(discordStatus?.Invoke() ?? "Sin vincular", new Thickness(0, 7, 12, 0)); discordInfo.Children.Add(discordState); discordBody.Children.Add(discordInfo);
        var discordButton = ProfileDialog.DialogButton(discordLinked?.Invoke() == true ? "Desvincular" : "Vincular Discord", false);
        AutomationProperties.SetAutomationId(discordButton, "ManageDiscordLink");
        Grid.SetColumn(discordButton, 1); discordBody.Children.Add(discordButton); discord.Child = discordBody;
        var installation = Card();
        var installBody = new StackPanel();
        installBody.Children.Add(Title("Carpeta de instalación"));
        var pathRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _installDirectory = new TextBox { Text = _originalBaseDirectory, ToolTip = _originalBaseDirectory };
        AutomationProperties.SetName(_installDirectory, "Carpeta de instalación");
        AutomationProperties.SetAutomationId(_installDirectory, "InstallDirectoryInput");
        _installDirectory.TextChanged += (_, _) => { _installDirectory.ToolTip = _installDirectory.Text; _installDirectory.BorderBrush = ProfileDialog.ResourceBrush("Line"); if (validation is not null) validation.Visibility = Visibility.Collapsed; };
        pathRow.Children.Add(_installDirectory);
        var folderName = new TextBlock
        {
            Text = "\\" + _installationFolderName + (source.SelectedEdition == PackEdition.DestinyLite ? "-Lite" : source.SelectedEdition == PackEdition.DestinyStaff ? "-Staff" : ""),
            FontSize = 12, Foreground = ProfileDialog.ResourceBrush("Muted"), VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 0, 0)
        };
        folderName.ToolTip = folderName.Text;
        AutomationProperties.SetName(folderName, "Nombre fijo de la carpeta del juego");
        AutomationProperties.SetAutomationId(folderName, "FixedInstallationFolder");
        Grid.SetColumn(folderName, 1); pathRow.Children.Add(folderName);
        var browse = ProfileDialog.DialogButton("", false); browse.MinWidth = 42; browse.Width = 42; browse.Padding = new Thickness(0); browse.Margin = new Thickness(10, 0, 0, 0); browse.ToolTip = "Elegir carpeta base";
        browse.Content = new System.Windows.Shapes.Path { Data = IconGlyphs.Folder, Width = 19, Height = 19, Stretch = Stretch.Uniform, Fill = ProfileDialog.ResourceBrush("Gold") };
        AutomationProperties.SetName(browse, "Elegir carpeta base de instalación");
        browse.Click += (_, _) =>
        {
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Carpeta base de instalación", InitialDirectory = Directory.Exists(_installDirectory.Text) ? _installDirectory.Text : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Multiselect = false };
            if (picker.ShowDialog(Window.GetWindow(this)) == true) _installDirectory.Text = picker.FolderName;
        };
        Grid.SetColumn(browse, 2); pathRow.Children.Add(browse); installBody.Children.Add(pathRow);
        installation.Child = installBody;
        var game = Card();
        var gameBody = new StackPanel(); gameBody.Children.Add(Title("Preferencias generales"));
        var modes = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        RadioButton Mode(string label, string id, bool selected)
        {
            var radio = new RadioButton { Content = label, GroupName = "GameWindowMode", IsChecked = selected,
                Style = (Style)Application.Current.FindResource("GameModeOption"), Margin = new Thickness(0, 0, 8, 6) };
            AutomationProperties.SetAutomationId(radio, id); AutomationProperties.SetName(radio, label); modes.Children.Add(radio); return radio;
        }
        _windowed = Mode("Ventana", "WindowedMode", source.WindowMode == GameWindowMode.Windowed);
        _maximized = Mode("Maximizada", "MaximizedMode", source.WindowMode == GameWindowMode.Maximized);
        _fullscreen = Mode("Pantalla completa", "FullscreenMode", source.WindowMode == GameWindowMode.Fullscreen);
        gameBody.Children.Add(modes);
        var resolution = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        resolution.Children.Add(new TextBlock { Text = "Resolución en ventana", Foreground = ProfileDialog.ResourceBrush("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
        _gameWidth = new TextBox { Text = source.GameWidth.ToString(), Width = 86, MaxLength = 4, TextAlignment = TextAlignment.Center };
        _gameHeight = new TextBox { Text = source.GameHeight.ToString(), Width = 86, MaxLength = 4, TextAlignment = TextAlignment.Center };
        AutomationProperties.SetName(_gameWidth, "Ancho del juego en píxeles"); AutomationProperties.SetAutomationId(_gameWidth, "GameWidthInput");
        AutomationProperties.SetName(_gameHeight, "Alto del juego en píxeles"); AutomationProperties.SetAutomationId(_gameHeight, "GameHeightInput");
        foreach (var input in new[] { _gameWidth, _gameHeight })
            input.TextChanged += (_, _) => { input.BorderBrush = ProfileDialog.ResourceBrush("Line"); if (validation is not null) validation.Visibility = Visibility.Collapsed; };
        resolution.Children.Add(_gameWidth);
        resolution.Children.Add(new TextBlock { Text = "×", Foreground = ProfileDialog.ResourceBrush("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) });
        resolution.Children.Add(_gameHeight); gameBody.Children.Add(resolution);
        void UpdateResolution() { _gameWidth.IsEnabled = _gameHeight.IsEnabled = SelectedWindowMode == GameWindowMode.Windowed; }
        _windowed.Checked += (_, _) => UpdateResolution(); _maximized.Checked += (_, _) => UpdateResolution(); _fullscreen.Checked += (_, _) => UpdateResolution();
        UpdateResolution();
        gameBody.Children.Add(new Border { Background = ProfileDialog.ResourceBrush("Line"), Height = 1, Margin = new Thickness(0, 14, 0, 0) });
        var joinRow = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        joinRow.ColumnDefinitions.Add(new ColumnDefinition()); joinRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        joinRow.Children.Add(new TextBlock { Text = "Entrar automáticamente al servidor", VerticalAlignment = VerticalAlignment.Center });
        _autoJoin = new CheckBox { IsChecked = source.AutoJoinServer, Style = (Style)Application.Current.FindResource("AccountToggle") };
        AutomationProperties.SetName(_autoJoin, "Entrar automáticamente al servidor"); AutomationProperties.SetAutomationId(_autoJoin, "AutoJoinServerToggle");
        Grid.SetColumn(_autoJoin, 1); joinRow.Children.Add(_autoJoin); gameBody.Children.Add(joinRow);
        const string soundLabel = "Sonido de inicio del launcher";
        var soundRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        soundRow.ColumnDefinitions.Add(new ColumnDefinition());
        soundRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        soundRow.Children.Add(new TextBlock { Text = soundLabel, VerticalAlignment = VerticalAlignment.Center });
        _introSound = new CheckBox { IsChecked = source.IntroSoundEnabled, Style = (Style)Application.Current.FindResource("AccountToggle"),
            ToolTip = "Al desactivarlo, la animación se reproduce en silencio." };
        AutomationProperties.SetName(_introSound, soundLabel);
        AutomationProperties.SetAutomationId(_introSound, "IntroSoundToggle");
        Grid.SetColumn(_introSound, 1);
        soundRow.Children.Add(_introSound);
        gameBody.Children.Add(soundRow);
        const string betaLabel = "Recibir versiones beta del launcher";
        var betaRow = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        betaRow.ColumnDefinitions.Add(new ColumnDefinition());
        betaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var betaText = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        betaText.Children.Add(new TextBlock { Text = betaLabel, TextWrapping = TextWrapping.Wrap });
        betaText.Children.Add(Help("Prueba novedades antes de su lanzamiento. Pueden contener errores. El cambio se aplica al reiniciar.", new Thickness(0, 3, 0, 0)));
        betaRow.Children.Add(betaText);
        _betaUpdates = new CheckBox { IsChecked = source.BetaUpdates, Style = (Style)Application.Current.FindResource("AccountToggle"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_betaUpdates, betaLabel);
        AutomationProperties.SetAutomationId(_betaUpdates, "BetaUpdatesToggle");
        Grid.SetColumn(_betaUpdates, 1);
        betaRow.Children.Add(_betaUpdates);
        gameBody.Children.Add(betaRow);
        var presenceRow = new Grid();
        presenceRow.ColumnDefinitions.Add(new ColumnDefinition());
        presenceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var presenceText = new StackPanel();
        presenceText.Children.Add(Title("Discord Rich Presence"));
        presenceText.Children.Add(Help("Muestra tu actividad en Discord.", new Thickness(0, 7, 12, 0)));
        presenceRow.Children.Add(presenceText);
        _discordPresence = new CheckBox { IsChecked = source.DiscordRichPresence, Style = (Style)Application.Current.FindResource("AccountToggle"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_discordPresence, "Discord Rich Presence");
        Grid.SetColumn(_discordPresence, 1); presenceRow.Children.Add(_discordPresence);
        var presenceCard = Card();
        presenceCard.Padding = new Thickness(20, 17, 20, 17);
        presenceCard.Child = presenceRow;
        // The world map, per edition (default: on in Destiny and Staff, off in Lite).
        var mapRow = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        mapRow.ColumnDefinitions.Add(new ColumnDefinition()); mapRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var mapText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        mapText.Children.Add(new TextBlock { Text = "Descargar el mapa del mundo precargado", TextWrapping = TextWrapping.Wrap });
        var usedBytes = mapBytes?.Invoke() ?? 0;
        mapText.Children.Add(Help("Entre 0,5 y 0,8 GB por mundo" + (usedBytes > 0 ? $" · ahora ocupa {usedBytes / 1_048_576d:0} MB" : "")
            + ". Sin él, el juego lo genera poco a poco.", new Thickness(0, 3, 12, 0)));
        mapRow.Children.Add(mapText);
        _downloadMap = new CheckBox { IsChecked = source.DownloadsMap(source.SelectedEdition), Style = (Style)Application.Current.FindResource("AccountToggle"), VerticalAlignment = VerticalAlignment.Center };
        discordButton.Click += async (_, _) =>
        {
            var previousEdition = source.SelectedEdition;
            discordButton.IsEnabled = false;
            try { if (manageDiscord is not null) await manageDiscord(); }
            finally
            {
                discordState.Text = discordStatus?.Invoke() ?? "Sin vincular";
                discordButton.Content = discordLinked?.Invoke() == true ? "Desvincular" : "Vincular Discord";
                discordButton.IsEnabled = true;
                if (previousEdition == PackEdition.DestinyStaff && source.SelectedEdition == PackEdition.Destiny)
                {
                    currentPack.Text = $"{source.Destiny.Name}   ·   Minecraft {source.MinecraftVersion}";
                    folderName.Text = "\\" + _installationFolderName;
                    folderName.ToolTip = folderName.Text;
                    _downloadMap.IsChecked = source.DownloadsMap(source.SelectedEdition);
                }
            }
        };
        AutomationProperties.SetName(_downloadMap, "Descargar el mapa del mundo precargado"); AutomationProperties.SetAutomationId(_downloadMap, "DownloadMapToggle");
        Grid.SetColumn(_downloadMap, 1); mapRow.Children.Add(_downloadMap); gameBody.Children.Add(mapRow);
        game.Child = gameBody;
        var memory = Card();
        var memoryBody = new StackPanel(); memoryBody.Children.Add(Title("Memoria del juego"));
        var ramRow = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        ramRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ramRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var memoryPolicy = MemoryPolicy.System;
        var maximumRam = Math.Max(1, memoryPolicy.MaximumGb);
        memoryBody.Children.Add(Help($"Puedes asignar entre 1 y {maximumRam} GB de RAM en este equipo.", new Thickness(0, 6, 0, 0)));
        _ramSlider = new Slider { Style = (Style)Application.Current.FindResource("RamSlider"), Minimum = 1, Maximum = maximumRam, SmallChange = 1, LargeChange = 2, TickFrequency = 1, IsSnapToTickEnabled = true, Value = memoryPolicy.Normalize(source.RamGb), Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Top };
        _ramSlider.SetBinding(ToolTipProperty, new System.Windows.Data.Binding(nameof(Slider.Value)) { Source = _ramSlider, StringFormat = "{0:0} GB" });
        AutomationProperties.SetName(_ramSlider, "Memoria del juego en GB");
        _ramSlider.ValueChanged += (_, e) => { if (_syncingRam || _ramValue is null) return; _syncingRam = true; _ramValue.Text = ((int)Math.Round(e.NewValue)).ToString(); _syncingRam = false; };
        ramRow.Children.Add(_ramSlider);
        _ramValue = new TextBox { Text = source.RamGb.ToString(), Width = 60, MaxLength = 7, TextAlignment = TextAlignment.Center, FontSize = 16, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 5, 2, 5) };
        AutomationProperties.SetName(_ramValue, "Memoria en GB");
        AutomationProperties.SetAutomationId(_ramValue, "RamInput");
        var warningText = new StackPanel();
        var warningTitle = Title(MemoryPolicy.HighAllocationTitle);
        warningTitle.TextWrapping = TextWrapping.Wrap;
        warningTitle.Foreground = new SolidColorBrush(Color.FromRgb(255, 193, 108));
        warningText.Children.Add(warningTitle);
        var warningBody = Help(MemoryPolicy.HighAllocationHint, new Thickness(0, 5, 0, 0));
        warningBody.Foreground = new SolidColorBrush(Color.FromRgb(245, 222, 194));
        warningBody.FontSize = 13;
        warningText.Children.Add(warningBody);
        var ramWarning = new Border
        {
            Child = warningText, Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(15, 12, 15, 12),
            Background = new SolidColorBrush(Color.FromRgb(54, 34, 23)), CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.FromRgb(205, 135, 59)), BorderThickness = new Thickness(3, 1, 1, 1)
        };
        AutomationProperties.SetLiveSetting(ramWarning, AutomationLiveSetting.Polite);
        void UpdateRamWarning() => ramWarning.Visibility =
            int.TryParse(_ramValue.Text, out var gb) && memoryPolicy.IsHighAllocation(gb) ? Visibility.Visible : Visibility.Collapsed;
        UpdateRamWarning();
        _ramValue.TextChanged += (_, _) =>
        {
            UpdateRamWarning();
            _ramValue.BorderBrush = ProfileDialog.ResourceBrush("Line");
            if (validation is not null) validation.Visibility = Visibility.Collapsed;
            if (_syncingRam || !int.TryParse(_ramValue.Text, out var value)) return;
            _syncingRam = true; _ramSlider.Value = memoryPolicy.Normalize(value); _syncingRam = false;
            if (value > memoryPolicy.MaximumGb && validation is not null)
            {
                validation.Text = memoryPolicy.Warning; validation.Visibility = Visibility.Visible;
                _ramValue.BorderBrush = ProfileDialog.ResourceBrush("Error");
            }
        };
        var valueBadge = new Border { Height = 40, VerticalAlignment = VerticalAlignment.Top, Background = ProfileDialog.ResourceBrush("Canvas"), BorderBrush = ProfileDialog.ResourceBrush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
        valueBadge.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding(nameof(TextBox.BorderBrush)) { Source = _ramValue });
        var valueContents = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 12, 0) };
        valueContents.Children.Add(_ramValue);
        valueContents.Children.Add(new TextBlock { Text = "GB", Foreground = ProfileDialog.ResourceBrush("Muted"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        valueBadge.Child = valueContents;
        Grid.SetColumn(valueBadge, 1); ramRow.Children.Add(valueBadge);
        memoryBody.Children.Add(ramRow);
        memoryBody.Children.Add(ramWarning); memory.Child = memoryBody;
        var java = Card();
        var javaBody = new StackPanel();
        var javaHeading = new Grid();
        javaHeading.ColumnDefinitions.Add(new ColumnDefinition());
        javaHeading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var javaTitle = Title("Argumentos de Java"); javaTitle.VerticalAlignment = VerticalAlignment.Center;
        javaHeading.Children.Add(javaTitle);
        var resetJava = ProfileDialog.DialogButton("Restablecer", false);
        resetJava.Height = 30; resetJava.MinHeight = 30; resetJava.MinWidth = 0; resetJava.Padding = new Thickness(12, 4, 12, 4); resetJava.FontSize = 11;
        AutomationProperties.SetAutomationId(resetJava, "ResetJavaArguments");
        AutomationProperties.SetName(resetJava, "Restablecer argumentos de Java");
        Grid.SetColumn(resetJava, 1); javaHeading.Children.Add(resetJava);
        javaBody.Children.Add(javaHeading);
        _javaArguments = new TextBox { Text = source.JavaArguments, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinHeight = 74, MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 12,
            Margin = new Thickness(0, 12, 0, 0), MaxLength = 8192 };
        AutomationProperties.SetName(_javaArguments, "Argumentos de Java");
        AutomationProperties.SetAutomationId(_javaArguments, "JavaArgumentsInput");
        _javaArguments.TextChanged += (_, _) => { _javaArguments.BorderBrush = ProfileDialog.ResourceBrush("Line"); if (validation is not null) validation.Visibility = Visibility.Collapsed; };
        resetJava.Click += (_, _) => _javaArguments.Text = LauncherConfig.DefaultJavaArguments;
        javaBody.Children.Add(_javaArguments); java.Child = javaBody;
        var groupList = new StackPanel { Margin = new Thickness(0, 0, 22, 0) };
        var sections = new Grid();
        var scroller = new ScrollViewer
        {
            Content = sections, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        };
        var workspace = new Grid();
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(206) });
        workspace.ColumnDefinitions.Add(new ColumnDefinition());
        workspace.Children.Add(groupList);
        Grid.SetColumn(scroller, 1);
        workspace.Children.Add(scroller);
        Grid.SetRow(workspace, 1);
        layout.Children.Add(workspace);

        // Keep all editors alive while moving between sections, including uncommitted edits.
        RadioButton AddSection(string id, string title, string icon, params Border[] cards)
        {
            var section = new StackPanel { Visibility = Visibility.Collapsed };
            foreach (var card in cards)
            {
                card.Margin = new Thickness(0, section.Children.Count == 0 ? 0 : 12, 0, 0);
                section.Children.Add(card);
            }
            sections.Children.Add(section);
            var option = new RadioButton
            {
                GroupName = "SettingsSection", Content = title, Tag = Geometry.Parse(icon),
                Style = (Style)Application.Current.FindResource("SettingsSection")
            };
            AutomationProperties.SetAutomationId(option, id);
            AutomationProperties.SetName(option, title);
            option.Checked += (_, _) =>
            {
                foreach (UIElement other in sections.Children)
                    other.Visibility = other == section ? Visibility.Visible : Visibility.Collapsed;
                scroller.ScrollToTop();
            };
            groupList.Children.Add(option);
            return option;
        }
        var gameplay = AddSection("GameSection", "Juego",
            "M2 3 H22 V17 H2 Z M12 17 V21 M7 21 H17", game, installation);
        var performance = AddSection("PerformanceSection", "Rendimiento",
            "M5 5 H19 V19 H5 Z M9 9 H15 V15 H9 Z M9 2 V5 M15 2 V5 M9 19 V22 M15 19 V22 M2 9 H5 M2 15 H5 M19 9 H22 M19 15 H22", memory, java);
        var account = Card();
        var accountRow = new Grid();
        accountRow.ColumnDefinitions.Add(new ColumnDefinition());
        accountRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var accountInfo = new StackPanel();
        accountInfo.Children.Add(Title("Multicuentas"));
        accountInfo.Children.Add(Help("Cambia de jugador desde el perfil de la barra superior.", new Thickness(0, 6, 12, 0)));
        accountRow.Children.Add(accountInfo);
        Grid.SetColumn(_multiAccount, 1);
        accountRow.Children.Add(_multiAccount);
        account.Child = accountRow;
        AddSection("AccountsSection", "Cuentas y Discord",
            "M13 7 A4 4 0 1 1 5 7 A4 4 0 1 1 13 7 M1 21 V19 Q1 14 9 14 Q17 14 17 19 V21 M17 4 A4 4 0 0 1 17 11 M19 15 Q23 16 23 21", account, discord, presenceCard);
        gameplay.IsChecked = true;
        var footer = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        validation = Help("", new Thickness(0, 0, 0, 10)); validation.Foreground = ProfileDialog.ResourceBrush("Error"); validation.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(validation, AutomationLiveSetting.Polite); footer.Children.Add(validation);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var back = ProfileDialog.DialogButton("Volver", false); back.Margin = new Thickness(0, 0, 10, 0); back.Click += (_, _) => BackRequested?.Invoke(); actions.Children.Add(back);
        var save = ProfileDialog.DialogButton("Guardar ajustes", true); actions.Children.Add(save);
        save.Click += async (_, _) =>
        {
            void Error(string message, TextBox input)
            {
                var target = input == _ramValue || input == _javaArguments ? performance : gameplay;
                target.IsChecked = true;
                validation.Text = message;
                validation.Visibility = Visibility.Visible;
                input.BorderBrush = ProfileDialog.ResourceBrush("Error");
                // Resolve the new section and viewport before scrolling to the invalid field.
                layout.UpdateLayout();
                input.BringIntoView();
                input.Focus();
                input.SelectAll();
            }
            string path;
            try
            {
                path = Environment.ExpandEnvironmentVariables(_installDirectory.Text.Trim());
                if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) { Error("Elige una ruta completa, por ejemplo C:\\Juegos\\Destiny.", _installDirectory); return; }
                path = Path.Combine(Path.GetFullPath(path), _installationFolderName);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { Error("La ruta contiene caracteres no válidos. Elige otra carpeta.", _installDirectory); return; }
            if (!int.TryParse(_ramValue.Text, out var ram) || ram < 1) { Error("Introduce una cantidad de RAM válida en GB.", _ramValue); return; }
            if (ram > memoryPolicy.MaximumGb) { Error(memoryPolicy.Warning, _ramValue); return; }
            if (!int.TryParse(_gameWidth.Text, out var width) || width is < 640 or > 7680) { Error("El ancho debe estar entre 640 y 7680 píxeles.", _gameWidth); return; }
            if (!int.TryParse(_gameHeight.Text, out var height) || height is < 360 or > 4320) { Error("El alto debe estar entre 360 y 4320 píxeles.", _gameHeight); return; }
            try { JavaArguments.ValidateMemoryOverrides(_javaArguments.Text); }
            catch (FormatException ex) { Error(ex.Message, _javaArguments); return; }
            var updated = new LauncherConfig { PlayerName = source.PlayerName, MicrosoftAccountId = source.MicrosoftAccountId, SelectedEdition = source.SelectedEdition, InstallDirectory = path,
                MultiAccountEnabled = _multiAccount.IsChecked == true, Accounts = source.Accounts.ToList(), AutoJoinServer = _autoJoin.IsChecked == true,
                BetaUpdates = _betaUpdates.IsChecked == true,
                IntroSoundEnabled = _introSound.IsChecked == true,
                DiscordRichPresence = _discordPresence.IsChecked == true,
                GameWidth = width, GameHeight = height, WindowMode = SelectedWindowMode,
                RamGb = ram, JavaArguments = _javaArguments.Text, MinecraftVersion = source.MinecraftVersion, FabricLoaderVersion = source.FabricLoaderVersion, Destiny = source.Destiny, DestinyLite = source.DestinyLite, DestinyStaff = source.DestinyStaff,
                DownloadMapPackages = new Dictionary<PackEdition, bool>(source.DownloadMapPackages ?? []) };
            // Every edition keeps its own choice; only the selected one comes from this page, and only if the player changed it
            // (untouched, it keeps following the default).
            if ((_downloadMap.IsChecked == true) != source.DownloadsMap(source.SelectedEdition))
                updated.DownloadMapPackages[source.SelectedEdition] = _downloadMap.IsChecked == true;
            save.IsEnabled = false;
            try { if (SaveRequested is not null) await SaveRequested(updated); }
            catch (Exception ex) { Error(MainWindow.GetFriendlyError(ex), _installDirectory); }
            finally { save.IsEnabled = true; }
        };
        Grid.SetRow(actions, 1); footer.Children.Add(actions); Grid.SetRow(footer, 2); layout.Children.Add(footer); Content = layout;
        SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Height < 490;
            layout.Margin = compact ? new Thickness(24, 12, 24, 14) : new Thickness(32, 22, 32, 22);
            heading.Margin = new Thickness(0, 0, 0, compact ? 12 : 20);
            footer.Margin = new Thickness(0, compact ? 10 : 16, 0, 0);
        };
    }
    private static TextBlock Title(string text) => new() { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold };
    private static TextBlock Help(string text, Thickness margin) => new() { Text = text, FontSize = 12, Foreground = ProfileDialog.ResourceBrush("Muted"), TextWrapping = TextWrapping.Wrap, Margin = margin };
    private static Border Card() => new() { Background = ProfileDialog.ResourceBrush("Panel"), BorderBrush = ProfileDialog.ResourceBrush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(20, 15, 20, 15) };
}
