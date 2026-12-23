using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

namespace DestinyLauncher.Linux;

public sealed partial class MainWindow
{
    private async Task<bool> ConfirmDiscardSettingsAsync()
    {
        var body = new StackPanel { Margin = new Thickness(24, 22, 24, 24) };
        body.Children.Add(new TextBlock { Text = "Tienes cambios en los ajustes. Puedes seguir editándolos o descartarlos.", TextWrapping = TextWrapping.Wrap, Foreground = Brush("#BDC2CD") });
        var dialog = CreateDialog("Cambios sin guardar", body, 470, 230);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Margin = new Thickness(0, 24, 0, 0) };
        var accepted = false;
        var back = DialogButton("Seguir editando"); back.Click += (_, _) => dialog.Close();
        var discard = DialogButton("Descartar cambios", true); discard.Click += (_, _) => { accepted = true; dialog.Close(); };
        actions.Children.Add(back); actions.Children.Add(discard); body.Children.Add(actions);
        await ShowOwnedDialogAsync(dialog); return accepted;
    }
    private async Task ShowProfileDialogAsync()
    {
        var editor = new ProfileEditor();
        var input = editor.NameInput;
        var originalName = _launcher.Settings.PlayerName ?? "";
        editor.Landscape.Background = new ImageBrush { Source = HeroPosterImage.Source as IImageBrushSource, Stretch = Stretch.UniformToFill };
        editor.Symbol.Content = MicrosoftSymbol(18);
        editor.ProviderText.Text = string.IsNullOrEmpty(_launcher.Settings.MicrosoftAccountId)
            ? "Iniciar sesión con Microsoft" : "Cerrar sesión de Microsoft";
        input.Text = originalName;
        var save = editor.Save;
        void Refresh(bool editing)
        {
            var preview = new ProfilePreview(input.Text ?? "", originalName, editing);
            save.IsEnabled = preview.Valid;
            editor.Count.Text = $"{preview.Input.Length} / {input.MaxLength}";
            editor.PreviewName.Text = preview.DisplayName;
            editor.Portrait.Source = preview.ShowPortrait ? PlayerHead.Source : null;
            editor.Initial.Text = editor.Portrait.Source != null ? "" : preview.Initial;
            editor.Hint.Text = preview.Hint;
            editor.Hint.Foreground = Brush(preview.Error ? "#E0A396" : "#BDC2CD");
        }
        Refresh(false);
        input.TextChanged += (_, _) => Refresh(input.Text != originalName);
        var body = new ScrollViewer { Content = editor, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var dialog = CreateDialog("Tu perfil", body, 460, 420, ProfilePreview.Glyph);
        dialog.SizeToContent = SizeToContent.Height;
        if (Screens.ScreenFromWindow(this) is { } screen)
            dialog.MaxHeight = screen.WorkingArea.Height / screen.Scaling - 24;
        editor.Cancel.Click += (_, _) => dialog.Close();
        save.Click += (_, _) =>
        {
            var name = (input.Text ?? "").Trim();
            if (!LauncherConfig.ValidPlayerName(name)) return;
            _launcher.Settings.PlayerName = name; _launcher.SaveSettings(); RefreshProfile(); dialog.Close();
        };
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter && save.IsEnabled) { save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; } };
        editor.Microsoft.Click += async (_, _) => { dialog.Close(); await SignInMicrosoftAsync(); };
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        await ShowOwnedDialogAsync(dialog);
    }
    private async Task SignInMicrosoftAsync(bool addAnother = false)
    {
        if (_isBusy) return;
        SetBusy(true, "Preparando la cuenta Microsoft…");
        try
        {
            if (!addAnother && !string.IsNullOrWhiteSpace(_launcher.Settings.MicrosoftAccountId)) await Task.Run(_launcher.SignOutMicrosoft);
            else
            {
                var browser = new LinuxSystemBrowserWebUI();
                var progress = new Progress<string>(message => SetStatus(message, ""));
                await Task.Run(() => _launcher.SignInMicrosoftAsync(browser, browser.RedirectUri, progress, _uiLifetime.Token));
            }
            RefreshProfile(); SetStatus("", "");
        }
        catch (Exception ex) { SetStatus(MicrosoftAccountService.FriendlyError(ex), "", true); }
        finally { SetBusy(false); }
    }
    private void GameOptions_Click(object? sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { Width = 300, Placement = PlacementMode.Top, HorizontalOffset = -244 };
        void Add(string label, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled && !_isBusy };
            item.Click += (_, _) => action(); menu.Items.Add(item);
        }
        Add("Ajustes del juego", () => ShowPage("settings"));
        Add("Crear acceso directo en el escritorio", CreateDesktopShortcut);
        Add("Ver capturas", () => { var path = Path.Combine(_launcher.Paths.GameDirectory, "screenshots"); Directory.CreateDirectory(path); OpenPath(path); }, Directory.Exists(_launcher.Paths.GameDirectory));
        Add("Comprobar versión del modpack", () => _ = RefreshCatalogAsync());
        menu.Items.Add(new Separator { Margin = new Thickness(8, 4) });
        Add("Reparar modpack", () => _ = ShowRepairAsync(), Directory.Exists(InstancePath()));
        var profileConfig = _launcher.Paths.ProfileConfigDirectory(_launcher.Settings.SelectedEdition switch
        { PackEdition.DestinyLite => "destiny-lite", PackEdition.DestinyStaff => "destiny-staff", _ => "destiny" });
        Add("Abrir configuración de este perfil", () => OpenPath(profileConfig), Directory.Exists(profileConfig));
        Add("Tiempo de juego e historial", () => _ = ShowSessionsAsync());
        if (LinuxUpdateInstaller.IsPackage && !App.IsLocalTestBuild)
            Add("Buscar actualización del launcher", () => _ = CheckLauncherUpdateAsync(manual: true), !_checkingLauncher);
        GameOptionsButton.ContextMenu = menu; menu.Open(GameOptionsButton);
    }
    private async Task ShowRepairAsync()
    {
        var body = new StackPanel { Margin = new Thickness(24, 22, 24, 24) };
        body.Children.Add(new TextBlock { Text = $"¿Restaurar los archivos oficiales de {EditionText.Text}?", TextWrapping = TextWrapping.Wrap });
        var remove = new CheckBox { Content = "Borrar mods de terceros", IsChecked = false, Margin = new Thickness(0, 20, 0, 0) }; remove.Classes.Add("repair"); body.Children.Add(remove);
        var dialog = CreateDialog("Reparar modpack", body, 470, 260);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Margin = new Thickness(0, 24, 0, 0) };
        var cancel = DialogButton("Cancelar"); cancel.Click += (_, _) => dialog.Close();
        var repair = DialogButton("Reparar", true);
        repair.Click += async (_, _) =>
        {
            dialog.Close(); SetBusy(true, "Comprobando archivos");
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_uiLifetime.Token);
            var progress = BeginControl(cancellation);
            try { await _launcher.RepairPackAsync(_launcher.Settings.SelectedEdition, remove.IsChecked == true, progress, cancellation.Token); SetStatus("Modpack reparado", ""); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested && !_uiLifetime.IsCancellationRequested) { SetStatus("Reparación cancelada", "Puedes volver a intentarlo cuando quieras."); }
            catch (Exception ex) { SetStatus("No se pudo reparar el modpack", ex.Message, true); }
            finally { _packCancellation = null; if (!_uiLifetime.IsCancellationRequested) { SetBusy(false); UpdateVersions(); } }
        };
        actions.Children.Add(cancel); actions.Children.Add(repair); body.Children.Add(actions);
        await ShowOwnedDialogAsync(dialog);
    }
    private void CreateDesktopShortcut()
    {
        if (!OperatingSystem.IsLinux()) { SetStatus("Acceso directo de Linux", "Esta opción crea un archivo .desktop al ejecutar el launcher en Linux."); return; }
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desktop)) desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop");
            Directory.CreateDirectory(desktop);
            var executable = Environment.ProcessPath ?? throw new IOException("No se encontró el ejecutable.");
            var edition = _launcher.Settings.SelectedEdition;
            var name = edition switch { PackEdition.DestinyLite => "Destiny Lite", PackEdition.DestinyStaff => "Destiny Staff", _ => "Destiny" };
            var file = Path.Combine(desktop, "Destiny Launcher - " + name + ".desktop");
            static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$").Replace("%", "%%") + "\"";
            var arguments = " --edition " + edition + (App.DataRoot is null ? "" : " --data-root " + Quote(_launcher.Paths.Root));
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "destiny-emblem.png");
            File.WriteAllText(file, $"[Desktop Entry]\nVersion=1.0\nType=Application\nName=Destiny Launcher - {name}\nExec={Quote(executable)}{arguments}\nIcon={icon}\nTerminal=false\nCategories=Game;\n");
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            SetStatus("Acceso directo creado", "");
        }
        catch (Exception ex) { SetStatus("No se pudo crear el acceso directo", ex.Message, true); }
    }
    private async void InstallationOptions_Click(object? sender, RoutedEventArgs e)
    {
        if (_isBusy || _checkingCatalog || _activeDialog is not null) return;
        if (_discord.HasCredentialMarker) await RefreshDiscordAsync();
        if (_uiLifetime.IsCancellationRequested || _activeDialog is not null) return;
        await ShowDiscordAccessAsync();
    }

    private async Task ShowDiscordAccessAsync()
    {
        var linked = _discord.HasCredentialMarker;
        var access = _discord.Access;
        var body = new Grid { RowDefinitions = new RowDefinitions("100,Auto,*,Auto"), Margin = new Thickness(24, 18, 24, 23) };
        var labels = new StackPanel { Margin = new Thickness(20, 0), VerticalAlignment = VerticalAlignment.Center, Spacing = 5 };
        labels.Children.Add(new TextBlock { Text = "COMUNIDAD", FontSize = 11, Foreground = GoldLetter });
        labels.Children.Add(new TextBlock { Text = "Destiny Dynasty", FontFamily = new FontFamily("Georgia, Liberation Serif, DejaVu Serif"), FontSize = 25 });
        body.Children.Add(new Border
        {
            Background = new ImageBrush { Source = DestinyArtwork.Source as IImageBrushSource, Stretch = Stretch.UniformToFill },
            CornerRadius = new CornerRadius(10),
            Child = new Border
            {
                CornerRadius = new CornerRadius(10), Child = labels,
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops = [new GradientStop(Color.Parse("#F50D111A"), 0), new GradientStop(Color.Parse("#B00C0F15"), .42), new GradientStop(Colors.Transparent, 1)]
                }
            }
        });
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 20, 0, 6) };
        heading.Children.Add(new Avalonia.Controls.Shapes.Path { Data = LinuxIconGlyphs.Discord, Fill = Brush("#B7BFFF"), Width = 20, Height = 17, Stretch = Stretch.Uniform });
        heading.Children.Add(new TextBlock { Text = access?.Username ?? (linked ? "Sesión sin verificar" : "Vincula tu cuenta"), FontWeight = FontWeight.SemiBold, FontSize = 15, MaxWidth = 400, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetRow(heading, 1);
        body.Children.Add(heading);
        var message = new TextBlock
        {
            Text = _launcher.StaffAllowed && access?.Staff == true ? "Tienes acceso a Destiny Staff. Ya puedes elegir esta edición desde Instalación."
                : access is not null ? "Tu cuenta de Discord está vinculada. Puedes gestionar la vinculación desde Ajustes."
                : linked ? "No hemos podido verificar tu sesión de Discord. Comprueba tu conexión y vuelve a intentarlo."
                : "Inicia sesión con Discord para acceder a más opciones. La vinculación se completa en tu navegador.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brush("#BDC2CD"), LineHeight = 20
        };
        Grid.SetRow(message, 2);
        body.Children.Add(message);
        var dialog = CreateDialog("Acceso con Discord", body, 488, 342,
            "M12 2L22 6V12Q22 19 12 23Q2 19 2 12V6Z M8 12L11 15L16 9");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
        Grid.SetRow(actions, 3);
        body.Children.Add(actions);
        var dismiss = DialogButton(linked ? "Cerrar" : "Cancelar");
        dismiss.Click += (_, _) => dialog.Close();
        actions.Children.Add(dismiss);
        var proceed = false;
        var action = DialogButton(!linked ? "Vincular Discord" : access is null ? "Reintentar" : "Ir a ajustes", true);
        action.MinWidth = 148;
        action.Click += (_, _) => { proceed = true; dialog.Close(); };
        actions.Children.Add(action);
        await ShowOwnedDialogAsync(dialog);
        if (!proceed) return;
        if (!linked) await ManageDiscordAsync();
        else if (access is null) InstallationOptions_Click(null, new RoutedEventArgs());
        else { ShowPage("settings"); SelectSettingsTab("Accounts"); }
    }

    private async void DiscordSettings_Click(object? sender, RoutedEventArgs e)
    {
        await ManageDiscordAsync();
    }
    private void RefreshDiscordStatus()
    {
        DiscordStatusText.Text = _discord.Access is { } access ? access.Username + (access.Staff ? " · Staff" : "") : _discord.HasCredentialMarker ? "Sin verificar" : "Sin vincular";
        DiscordSettingsButton.Content = _discord.HasCredentialMarker ? "Desvincular" : "Vincular Discord";
    }
    private async Task RefreshDiscordAsync()
    {
        try
        {
            var access = _discord.HasCredentialMarker ? await Task.Run(() => _discord.RefreshAsync(_uiLifetime.Token)) : null;
            if (_uiLifetime.IsCancellationRequested) return;
            _launcher.SetStaffAccess(access?.Staff == true);
            if (_requestedStaff && access?.Staff == true && !_discordChecked) _launcher.SelectEdition(PackEdition.DestinyStaff);
        }
        catch (OperationCanceledException) when (_uiLifetime.IsCancellationRequested) { }
        catch (Exception ex) { if (!_uiLifetime.IsCancellationRequested) { _launcher.SetStaffAccess(false); SetStatus("Discord no disponible", LinuxDiscordLinkService.FriendlyError(ex), true); } }
        finally { if (!_uiLifetime.IsCancellationRequested) { _discordChecked = true; RefreshDiscordStatus(); UpdateVersions(); UpdateEditionLayout(); } }
    }
    private async Task ManageDiscordAsync()
    {
        if (_isBusy) return;
        var previousEdition = _launcher.Settings.SelectedEdition;
        if (_discord.HasCredentialMarker)
        {
            if (!await ConfirmAsync("Desvincular Discord", "¿Desvincular esta cuenta de Discord?", "Desvincular", "Cancelar")) return;
            try { await _discord.UnlinkAsync(_uiLifetime.Token); }
            catch (OperationCanceledException) when (_uiLifetime.IsCancellationRequested) { return; }
            catch (Exception ex) { await InformAsync("Discord", LinuxDiscordLinkService.FriendlyError(ex)); return; }
        }
        else
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_uiLifetime.Token);
            var body = new StackPanel { Margin = new Thickness(24) };
            var status = new TextBlock { Text = "Conectando…", TextWrapping = TextWrapping.Wrap, Foreground = Brush("#BDC2CD"), Margin = new Thickness(0, 0, 0, 24) };
            body.Children.Add(status);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
            var dialog = CreateDialog("Vincular Discord", body, 460, 240);
            var cancel = DialogButton("Cancelar"); cancel.Click += (_, _) => dialog.Close();
            var retry = DialogButton("Reintentar", true); retry.IsVisible = false;
            actions.Children.Add(cancel); actions.Children.Add(retry); body.Children.Add(actions);
            async Task Link()
            {
                retry.IsVisible = false; status.Text = "Conectando…"; status.Foreground = Brush("#BDC2CD");
                var progress = new Progress<string>(message => status.Text = message);
                try { await Task.Run(() => _discord.LinkAsync(uri => OpenPath(uri.AbsoluteUri), progress, cancellation.Token)); if (!cancellation.IsCancellationRequested) dialog.Close(); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception ex) { if (!cancellation.IsCancellationRequested) { status.Text = LinuxDiscordLinkService.FriendlyError(ex); status.Foreground = Brush("#E0A396"); retry.IsVisible = true; } }
            }
            dialog.Opened += async (_, _) => await Link();
            retry.Click += async (_, _) => await Link();
            dialog.Closed += (_, _) => cancellation.Cancel();
            await ShowOwnedDialogAsync(dialog);
        }
        await RefreshDiscordAsync();
        if (_page == "settings" && previousEdition != _launcher.Settings.SelectedEdition) LoadEditionSettings();
        await RefreshCatalogAsync();
    }
    private async Task<bool> ConfirmAsync(string title, string message, string acceptText, string cancelText, Window? owner = null)
    {
        var body = new StackPanel { Margin = new Thickness(24, 22, 24, 24) };
        body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Brush("#BDC2CD") });
        var dialog = CreateDialog(title, body, 470, 230);
        dialog.SizeToContent = SizeToContent.Height;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Margin = new Thickness(0, 24, 0, 0) };
        var accepted = false;
        var cancel = DialogButton(cancelText); cancel.Click += (_, _) => dialog.Close();
        var accept = DialogButton(acceptText, true); accept.Click += (_, _) => { accepted = true; dialog.Close(); };
        actions.Children.Add(cancel); actions.Children.Add(accept); body.Children.Add(actions);
        await ShowOwnedDialogAsync(dialog, owner); return accepted;
    }
    private async Task InformAsync(string title, string message, Window? owner = null)
    {
        var body = new StackPanel { Margin = new Thickness(24, 22, 24, 24), Spacing = 24 };
        body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Brush("#BDC2CD") });
        var dialog = CreateDialog(title, body, 470, 230);
        dialog.SizeToContent = SizeToContent.Height;
        var accept = DialogButton("Entendido", true); accept.HorizontalAlignment = HorizontalAlignment.Right; accept.Click += (_, _) => dialog.Close();
        body.Children.Add(accept); await ShowOwnedDialogAsync(dialog, owner);
    }
    private static Button DialogButton(string text, bool primary = false)
    {
        var button = new Button { Content = text, MinWidth = 108, Height = 40, Padding = new Thickness(16, 8) };
        button.Classes.Add(primary ? "gold" : "dialog"); return button;
    }
    private void SetListDialogHeight(Window dialog, double desired)
    {
        // X11 freezes the initial size of non-resizable windows. Set equal size
        // limits instead so changes to the number of rows reach the window manager.
        var area = Screens.ScreenFromWindow(this)?.WorkingArea;
        var height = Math.Min(desired, area is { } work ? work.Height / RenderScaling - 24 : desired);
        dialog.CanResize = true;
        dialog.MinWidth = dialog.MaxWidth = dialog.Width;
        dialog.MinHeight = 0;
        dialog.MinHeight = dialog.MaxHeight = dialog.Height = height;
        if (dialog.IsVisible)
            dialog.Position = new PixelPoint(dialog.Position.X, Position.Y + (int)Math.Round((Bounds.Height - height) * RenderScaling / 2));
    }

    private Window CreateDialog(string title, Control body, double width, double height, string? headingGlyph = null)
    {
        var dialog = new Window { Title = title, Width = Math.Ceiling(width * RenderScaling) / RenderScaling, Height = Math.Ceiling(height * RenderScaling) / RenderScaling, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, WindowDecorations = WindowDecorations.None,
            Background = Brushes.Transparent, TransparencyLevelHint = [WindowTransparencyLevel.Transparent], Foreground = Brush("#FAF6F0"), FontFamily = new FontFamily("Segoe UI, Noto Sans, Liberation Sans, DejaVu Sans") };
        var layout = new Grid { RowDefinitions = new RowDefinitions(headingGlyph is null ? "48,*" : "51,*") };
        var header = new Grid { Background = Brushes.Transparent };
        header.PointerPressed += (_, e) => { if (e.GetCurrentPoint(dialog).Properties.IsLeftButtonPressed) dialog.BeginMoveDrag(e); };
        header.Children.Add(new TextBlock { Text = title, FontFamily = new FontFamily("Georgia, Liberation Serif, DejaVu Serif"),
            FontSize = headingGlyph is null ? 18 : 25, Margin = new Thickness(headingGlyph is null ? 24 : 73, 0, 55, 0), VerticalAlignment = VerticalAlignment.Center });
        if (headingGlyph is not null)
            header.Children.Add(new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(headingGlyph), Stroke = Brush("#F3D176"),
                StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
                Width = 24, Height = 24, Stretch = Stretch.Uniform, Margin = new Thickness(32, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        var close = new Button { Content = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0 0L14 14M14 0L0 14"), Width = 14, Height = 14, Stroke = Brush("#BDC2CD"), StrokeThickness = 1.4 },
            Margin = new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        close.Classes.Add("chrome"); close.Classes.Add("close"); close.Click += (_, _) => dialog.Close(); header.Children.Add(close);
        header.Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0), Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = [new GradientStop(Colors.Transparent, 0), new GradientStop(Color.Parse("#64DFB750"), 1)] } });
        layout.Children.Add(header); Grid.SetRow(body, 1); layout.Children.Add(body);
        var surface = new Grid();
        surface.Children.Add(new Image { Source = LoadBitmap("experiment/obsidian-gold-v1/obsidian-texture.png"), Stretch = Stretch.UniformToFill, Opacity = .035, IsHitTestVisible = false });
        dialog.Closed += (_, _) =>
        {
            var grain = (Image)surface.Children[0];
            var texture = grain.Source as IDisposable;
            grain.Source = null;
            texture?.Dispose();
        };
        surface.Children.Add(layout);
        surface.SizeChanged += (_, _) => surface.Clip = new RectangleGeometry(new Rect(surface.Bounds.Size), 13, 13);
        dialog.Content = new Border { CornerRadius = new CornerRadius(14), BorderBrush = Brush("#77603B"), BorderThickness = new Thickness(1),
            Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative), GradientStops = [new GradientStop(Color.Parse("#20242E"), 0), new GradientStop(Color.Parse("#0D1117"), 1)] }, Child = surface };
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        dialog.Opened += (_, _) => UiMotion.Enter(body);
        _activeDialog = dialog;
        return dialog;
    }
    private async Task ShowOwnedDialogAsync(Window dialog, Window? owner = null)
    {
        _activeDialog = dialog;
        var surface = owner?.Content as Control ?? WindowFrame;
        var opacity = surface.Opacity;
        surface.Opacity = opacity * .75; _video?.Pause(); _newsTimer.Stop();
        try { await dialog.ShowDialog(owner ?? this); }
        finally
        {
            surface.Opacity = opacity;
            _activeDialog = owner;
            if (IsActive && _page == "home" && !_isBusy) _video?.Play();
            UpdateNewsPlayback();
            TryOpenPendingSection();
        }
    }
}



