using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

namespace DestinyLauncher.Linux;

public sealed partial class MainWindow
{
    private async void ManageInstallations_Click(object? sender, RoutedEventArgs e)
    {
        if (_isBusy || _checkingCatalog) return;
        try { _launcher.RegisterExistingInstallations(); }
        catch (Exception ex) { await InformAsync("No se pudieron comprobar las instalaciones", ex.Message); return; }
        var editions = new List<(PackEdition Id, string Slug, string Name)>
        {
            (PackEdition.Destiny, "destiny", "Destiny"),
            (PackEdition.DestinyLite, "destiny-lite", "Destiny Lite")
        };
        if (_launcher.StaffVisible) editions.Add((PackEdition.DestinyStaff, "destiny-staff", "Destiny Staff"));
        var body = new StackPanel { Margin = new Thickness(25, 18, 25, 22) };
        var header = new Grid();
        header.Children.Add(new TextBlock { Text = "EDICIONES", Foreground = GoldLetter, FontSize = 11 });
        var count = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right, Foreground = Brush("#BDC2CD"), FontSize = 11 };
        header.Children.Add(count);
        body.Children.Add(header);
        var dialog = CreateDialog("Mis instalaciones", body, 584, 332,
            "M2 7V5Q2 3 4 3H10L13 6H20Q22 6 22 8V10M2 7L4 20Q4 21 6 21H19Q20 21 20 20L23 10H3");
        var removing = false;
        dialog.Closing += (_, args) => args.Cancel = removing;
        var refresh = new List<Action>();
        void RefreshRows()
        {
            foreach (var refreshRow in refresh) refreshRow();
            var installed = editions.Count(item => InstalledVersion(item.Id).Length > 0);
            count.Text = installed == 1 ? "1 instalada" : $"{installed} instaladas";
            SetListDialogHeight(dialog, 332 + (_launcher.StaffVisible ? 82 : 0));
        }
        foreach (var (edition, slug, name) in editions)
        {
            var path = _launcher.Paths.Instance(slug);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*,Auto,Auto"), Margin = new Thickness(16, 0) };
            row.Children.Add(new Image { Source = EditionEmblem(edition), Width = 46, Height = 46, HorizontalAlignment = HorizontalAlignment.Left });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
            text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, FontSize = 15 });
            var detail = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
            text.Children.Add(detail);
            ToolTip.SetTip(text, path);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            var open = new Button
            {
                Content = new Avalonia.Controls.Shapes.Path { Data = LinuxIconGlyphs.Folder, Stretch = Stretch.Uniform, Width = 17, Height = 17, Fill = Brush("#F3D176") },
                Padding = new Thickness(0), Width = 39, Height = 39, Margin = new Thickness(0, 0, 9, 0)
            };
            ToolTip.SetTip(open, $"Abrir carpeta de {name}");
            Avalonia.Automation.AutomationProperties.SetName(open, $"Abrir carpeta de {name}");
            open.Click += (_, _) => OpenPath(path);
            Grid.SetColumn(open, 2);
            row.Children.Add(open);
            var remove = DialogButton("Desinstalar");
            remove.Background = Brush("#382021");
            remove.Foreground = Brush("#FFB7AA");
            remove.BorderBrush = Brush("#694040");
            Grid.SetColumn(remove, 3);
            row.Children.Add(remove);
            var frame = new Border
            {
                Margin = new Thickness(0, 10, 0, 0), CornerRadius = new CornerRadius(10), Height = 72,
                BorderThickness = new Thickness(1), BorderBrush = Brush("#343B47"), Background = Brush("#900E1118"), Child = row
            };
            body.Children.Add(frame);
            refresh.Add(() =>
            {
                var version = InstalledVersion(edition);
                frame.IsVisible = edition != PackEdition.DestinyStaff || _launcher.StaffVisible;
                open.IsEnabled = Directory.Exists(path);
                remove.IsEnabled = version.Length > 0 || File.Exists(Path.Combine(path, ".destiny-instance.json"));
                detail.Text = version.Length > 0 ? $"Versión {version}" : "Sin instalar";
                detail.Foreground = Brush(version.Length > 0 ? "#8EE0B7" : "#BDC2CD");
            });
            remove.Click += async (_, _) =>
            {
                var details = $"Se quitarán los mods y la configuración de {name}. Se conservarán las partidas, las capturas y los datos compartidos en:\n\n{_launcher.Paths.GameDirectory}";
                if (!await ConfirmAsync($"Desinstalar {name}", details, "Desinstalar", "Cancelar", dialog)) return;
                removing = true;
                body.IsEnabled = false;
                remove.Content = "Eliminando…";
                try
                {
                    await Task.Run(() => _launcher.RemoveInstance(slug));
                    UpdateVersions();
                    RefreshRows();
                }
                catch (Exception ex) { await InformAsync("No se pudo desinstalar", ex.Message, dialog); }
                finally { removing = false; remove.Content = "Desinstalar"; body.IsEnabled = true; }
            };
        }
        RefreshRows();
        var footer = new Grid { Margin = new Thickness(0, 20, 0, 0) };
        var requested = false;
        if (LinuxUpdateInstaller.IsPackage)
        {
            var uninstall = DialogButton("Desinstalar launcher");
            uninstall.HorizontalAlignment = HorizontalAlignment.Left;
            uninstall.Click += (_, _) => { requested = true; dialog.Close(); };
            footer.Children.Add(uninstall);
        }
        else footer.Children.Add(new TextBlock { Text = "Destiny Launcher  ·  Versión portátil", Foreground = Brush("#ADB3BF"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        var close = DialogButton("Cerrar");
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => dialog.Close();
        footer.Children.Add(close);
        body.Children.Add(footer);
        await ShowOwnedDialogAsync(dialog);
        if (!requested) return;
        if (!await ConfirmAsync("Desinstalar launcher", "Se eliminará Destiny Launcher. Tus perfiles, ajustes y modpacks se conservarán. El sistema solicitará tu contraseña.", "Desinstalar", "Cancelar")) return;
        _removingLauncher = true;
        SetBusy(true, "Desinstalando launcher…");
        var packageRemoved = false;
        try
        {
            var info = new ProcessStartInfo("/usr/bin/pkexec") { UseShellExecute = false };
            foreach (var arg in new[] { "/usr/bin/dpkg", "--remove", "destiny-launcher" }) info.ArgumentList.Add(arg);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("No se pudo iniciar el gestor de paquetes.");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException("No se completó la desinstalación o se canceló la autorización.");
            packageRemoved = true;
            await InformAsync("Hasta pronto", "Destiny Launcher se ha desinstalado. Gracias por formar parte de nuestra aventura. Tus perfiles y modpacks se han conservado.");
            _removingLauncher = false;
            Close();
        }
        catch (Exception ex)
        {
            _removingLauncher = false;
            if (packageRemoved) { Close(); return; }
            SetBusy(false); await InformAsync("No se pudo desinstalar", ex.Message);
        }
    }
}
