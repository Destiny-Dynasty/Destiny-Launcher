using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using DestinyLauncher.Models;
using static DestinyLauncher.InstallationUi;
using static DestinyLauncher.ProfileDialog;
using DestinyLauncher.Services;

namespace DestinyLauncher;

public partial class MainWindow
{
    private void ManageInstallations_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _checkingManifest) return;
        try { _installationData.RegisterConfigured(_config.InstallDirectory, StaffVisible); }
        catch (Exception ex) { LauncherDialog.Inform(this, "No se pudieron comprobar las instalaciones", ex.Message); return; }
        var dialog = new Window { Owner = this };
        var body = new StackPanel { Margin = new Thickness(26, 18, 26, 22) };
        var rows = new StackPanel();
        var heading = new DockPanel();
        var countLabel = Label("", "Muted", 12);
        countLabel.TextWrapping = TextWrapping.NoWrap;
        DockPanel.SetDock(countLabel, Dock.Right);
        heading.Children.Add(countLabel);
        var section = Label("EDICIONES", "GoldLetter", 11);
        section.FontWeight = FontWeights.SemiBold;
        heading.Children.Add(section);
        body.Children.Add(heading);
        body.Children.Add(rows);
        var removing = false;
        dialog.Closing += (_, args) => args.Cancel = removing;

        void Populate()
        {
            rows.Children.Clear();
            var count = 0;
            foreach (var (edition, pack, category) in new[]
            {
                (PackEdition.Destiny, _config.Destiny, "Edición completa"),
                (PackEdition.DestinyLite, _config.DestinyLite, "Edición ligera"),
                (PackEdition.DestinyStaff, _config.DestinyStaff, "Equipo de Destiny")
            })
            {
                var path = _paths.Instance(pack.Slug);
                var version = Installed(pack);
                var installed = !string.IsNullOrEmpty(version);
                var partial = !installed && File.Exists(Path.Combine(path, ".destiny-instance.json"));
                if (edition == PackEdition.DestinyStaff && !installed && !partial && _discord.Access?.Staff != true) continue;
                if (installed) count++;
                var row = new DockPanel();
                var emblem = new Image { Width = 46, Height = 46, Source = EditionEmblem(edition),
                    Margin = new Thickness(0, 0, 14, 0), Opacity = installed || partial ? 1 : .58 };
                row.Children.Add(emblem);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var title = Label(pack.Name, "Ink", 16);
                title.FontWeight = FontWeights.SemiBold;
                text.Children.Add(title);
                var subtitle = Label(installed ? $"Versión {version}" : partial ? "Instalación incompleta" : category,
                    installed ? "Success" : partial ? "Warning" : "Subtle", 12);
                subtitle.TextWrapping = TextWrapping.NoWrap;
                subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
                subtitle.Margin = new Thickness(0, 3, 8, 0);
                text.Children.Add(subtitle);
                if (installed || partial)
                {
                    var folder = DialogButton("", false);
                    folder.Content = new System.Windows.Shapes.Path { Data = IconGlyphs.Folder, Width = 17, Height = 17,
                        Stretch = System.Windows.Media.Stretch.Uniform, Fill = ResourceBrush("GoldBright") };
                    folder.MinWidth = folder.Width = folder.Height = 38;
                    folder.Padding = new Thickness(0);
                    folder.ToolTip = path;
                    AutomationProperties.SetName(folder, $"Abrir carpeta de {pack.Name}");
                    folder.Click += (_, _) =>
                    {
                        try { OpenDirectory(path); }
                        catch (Exception ex) { LauncherDialog.Inform(dialog, "No se pudo abrir la carpeta", ex.Message); }
                    };
                    var remove = RemoveButton("Desinstalar");
                    remove.Height = 38;
                    AutomationProperties.SetName(remove, $"Desinstalar {pack.Name}");
                    var controls = Actions(folder, remove);
                    DockPanel.SetDock(controls, Dock.Right);
                    row.Children.Add(controls);
                    remove.Click += async (_, _) =>
                    {
                        if (!ConfirmRemoval(dialog, pack.Name, emblem.Source, _paths.GameDirectory, edition == PackEdition.Destiny)) return;
                        removing = true;
                        body.IsEnabled = false;
                        remove.Content = "Eliminando…";
                        try
                        {
                            await Task.Run(() => _installationData.RemoveInstance(path));
                            _editionChecks.Remove(edition);
                            if (_config.SelectedEdition == edition)
                            {
                                _manifestCheck = null;
                                if (edition == PackEdition.DestinyStaff && !StaffVisible) ResetStaffSelection();
                            }
                            Refresh();
                            Populate();
                        }
                        catch (Exception ex) { LauncherDialog.Inform(dialog, "No se pudo desinstalar", ex.Message); }
                        finally { removing = false; remove.Content = "Desinstalar"; body.IsEnabled = true; }
                    };
                }
                else
                {
                    var absent = Label("Sin instalar", "Subtle", 12);
                    DockPanel.SetDock(absent, Dock.Right);
                    row.Children.Add(absent);
                }
                row.Children.Add(text);
                var card = InstallationUi.Panel(row);
                card.Margin = new Thickness(0, 10, 0, 0);
                rows.Children.Add(card);
            }
            countLabel.Text = count == 1 ? "1 instalada" : $"{count} instaladas";
        }
        Populate();
        var footer = new DockPanel { Margin = new Thickness(0, 20, 0, 0) };
        var close = DialogButton("Cerrar", false);
        close.Click += (_, _) => dialog.Close();
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        var uninstallLauncher = false;
        if (LauncherInstallation.Read(AppContext.BaseDirectory) is not null)
        {
            var launcher = DialogButton("Desinstalar launcher", false);
            launcher.HorizontalAlignment = HorizontalAlignment.Left;
            launcher.Click += (_, _) => { uninstallLauncher = true; dialog.Close(); };
            footer.Children.Add(launcher);
        }
        else footer.Children.Add(Label("Destiny Launcher  ·  Versión portátil", "Subtle", 12));
        body.Children.Add(footer);
        InstallationUi.Frame(dialog, "Mis instalaciones", body, 584, Folders);
        dialog.ShowDialog();
        if (!uninstallLauncher) return;
        if (_previewMode) { LauncherDialog.Inform(this, "Vista de prueba", "La desinstalación no está disponible en la vista de prueba."); return; }
        try
        {
            _ = FindInstalledUninstaller();
            var info = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("No se encontró el ejecutable del launcher.")) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory, CreateNoWindow = true };
            info.ArgumentList.Add("--uninstall-handoff"); info.ArgumentList.Add(Environment.ProcessId.ToString());
            using var handoff = Process.Start(info) ?? throw new InvalidOperationException("No se pudo iniciar el desinstalador.");
            Close();
        }
        catch (Exception ex) { LauncherDialog.Inform(this, "No se pudo abrir el desinstalador", ex.Message); }
    }

    internal static string FindInstalledUninstaller()
    {
        if (LauncherInstallation.Read(AppContext.BaseDirectory) is null) throw new InvalidOperationException("Esta copia no está instalada mediante el instalador de Windows.");
        var candidates = Directory.GetFiles(AppContext.BaseDirectory, "unins*.exe").Where(p => Regex.IsMatch(Path.GetFileName(p), @"^unins\d{3}\.exe$", RegexOptions.IgnoreCase)).ToArray();
        return candidates.Length == 1 ? candidates[0] : throw new InvalidOperationException("No se pudo identificar el desinstalador. Usa Aplicaciones instaladas de Windows.");
    }
}
