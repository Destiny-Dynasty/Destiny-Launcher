using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

namespace DestinyLauncher;

public partial class MainWindow
{
    private readonly DiscordPresence _presence = new();
    private LaunchDownloadInfo? _launchDownload;
    private LauncherSection? _pendingSection;

    internal void OpenSection(LauncherSection section)
    {
        if (_closed) return;
        if (_busy || _updateDialogOpen) { _pendingSection = section; return; }
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        switch (section)
        {
            case LauncherSection.Home: ShowHomePage(); break;
            case LauncherSection.Installation: ShowInstallationPage(); break;
            case LauncherSection.Settings: ShowSettingsPage(); break;
            case LauncherSection.Sessions: ShowSessions(); break;
        }
    }

    internal void SetPresence(string text = "Usando Destiny Launcher")
    {
        if (!_previewMode && !_closed) _presence.Set(_config.DiscordRichPresence, text);
    }

    private void RenderLaunchSteps(string[] states)
    {
        for (var i = 0; i < states.Length; i++)
        {
            var row = (Grid)LaunchSteps.Children[i];
            var icon = (TextBlock)row.Children[0];
            var status = (TextBlock)row.Children[2];
            status.Text = states[i];
            icon.Text = states[i] switch { "Completado" => "✓", "Pendiente" or "Omitido" => "○", "Sin actualizar" => "!", _ => "◉" };
            icon.Foreground = states[i] == "Completado" ? Brush("Success") : states[i] == "Pendiente" ? Brush("Muted") : Brush("Gold");
        }
        LaunchSteps.Visibility = Visibility.Visible;
    }

    private void ShowSessions() => CreateSessionsDialog(new LocalSessions(_paths).Read(_config), _config.PlayerName).ShowDialog();

    internal void PreviewLaunchDownload()
    {
        SetBusy(true, "Descargando mapa");
        _launchDownload = new LaunchDownloadInfo();
        _launchDownload.Update("Descargando mapa · 0/524288000 bytes", 0);
        const string progress = "Descargando mapa · 209715200/524288000 bytes";
        var detail = _launchDownload.Update(progress, 30);
        RenderLaunchSteps(_launchDownload.Steps);
        SetNotice(LauncherPresentation.ProgressStatus(progress), detail, "Gold");
        Progress.IsIndeterminate = false;
        Progress.Value = .4;
    }

    internal Window CreateSessionsDialog(LocalSessions.Summary summary, string? player)
    {
        var dialog = new Window { Owner = this };
        var body = new DockPanel { Margin = new Thickness(24, 18, 24, 20) };
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 15) };
        TextBlock Text(string text, double size, string tone = "Ink") =>
            new() { Text = text, FontSize = size, Foreground = Brush(tone), TextWrapping = TextWrapping.Wrap };
        heading.Children.Add(Text(string.IsNullOrWhiteSpace(player) ? "Perfil actual" : player, 13, "Muted"));
        var time = Text(LocalSessions.Duration(summary.Seconds), 29, "GoldBright"); time.Margin = new Thickness(0, 4, 0, 2);
        heading.Children.Add(time);
        heading.Children.Add(Text($"Tiempo de juego · {summary.Played} sesiones iniciadas", 12, "Muted"));
        var label = Text("HISTORIAL DE SESIONES", 11, "Gold"); label.Margin = new Thickness(0, 18, 0, 0);
        heading.Children.Add(label);
        DockPanel.SetDock(heading, Dock.Top); body.Children.Add(heading);
        var close = ProfileDialog.DialogButton("Cerrar", true); close.IsDefault = true; close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 12, 0, 0); close.Click += (_, _) => dialog.Close();
        DockPanel.SetDock(close, Dock.Bottom); body.Children.Add(close);
        var list = new StackPanel();
        if (summary.History.Length == 0) list.Children.Add(Text("Todavía no hay sesiones guardadas para este perfil.", 13, "Muted"));
        foreach (var session in summary.History)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var entry = new StackPanel();
            entry.Children.Add(Text(session.Edition, 13));
            entry.Children.Add(Text($"{session.Started.ToLocalTime():g}  ·  {LocalSessions.Duration(session.Seconds)}", 11, "Muted"));
            row.Children.Add(entry);
            var status = Text(session.ExitCode is { } code && code != 0 ? $"{session.Result} ({code})" : session.Result, 12,
                session.Result == "Completado" ? "Success" : "GoldBright");
            status.Margin = new Thickness(10, 0, 0, 0); status.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(status, 1); row.Children.Add(status);
            list.Children.Add(new Border { Child = row, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 6),
                Background = Brush("Panel"), BorderBrush = Brush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) });
        }
        body.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        DialogChrome.Create(dialog, "Tiempo de juego", body, 580, 470);
        return dialog;
    }
}
