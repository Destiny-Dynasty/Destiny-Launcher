using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

namespace DestinyLauncher.Linux;

public sealed partial class MainWindow
{
    private readonly DiscordPresence _presence = new();
    private LaunchDownloadInfo? _launchDownload;
    private LauncherSection? _pendingSection;

    internal void OpenSection(LauncherSection section)
    {
        if (_uiLifetime.IsCancellationRequested) return;
        if (_isBusy || _activeDialog is not null) { _pendingSection = section; return; }
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (section == LauncherSection.Sessions) { _ = ShowSessionsAsync(); return; }
        ShowPage(section switch { LauncherSection.Installation => "installation", LauncherSection.Settings => "settings", _ => "home" });
    }

    private void SetPresence(string text = "Usando Destiny Launcher")
    {
        if (!App.IsVisualAudit && !_uiLifetime.IsCancellationRequested) _presence.Set(_launcher.Settings.DiscordRichPresence, text);
    }

    private void TryOpenPendingSection()
    {
        if (_isBusy || _activeDialog is not null || _pendingSection is not { } section) return;
        _pendingSection = null;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => OpenSection(section));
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
            icon.Foreground = Brush(states[i] == "Completado" ? "#A8C398" : states[i] == "Pendiente" ? "#B3AC9E" : "#E2C58B");
        }
        LaunchSteps.IsVisible = true;
    }

    private Task ShowSessionsAsync() =>
        ShowOwnedDialogAsync(CreateSessionsDialog(new LocalSessions(_launcher.Paths).Read(_launcher.Settings), _launcher.Settings.PlayerName));

    private Task PreviewSessionsAsync()
    {
        var now = DateTimeOffset.Now;
        return ShowOwnedDialogAsync(CreateSessionsDialog(new LocalSessions.Summary(8750, 5, [
            new(Guid.NewGuid(), "", "Destiny", now.AddHours(-1), 3550, "Completado", 0),
            new(Guid.NewGuid(), "", "Destiny Lite", now.AddDays(-1), 5200, "Completado", 0),
            new(Guid.NewGuid(), "", "Destiny", now.AddDays(-2), 12, "Error de arranque", 1)]), "Jugador"));
    }

    private void PreviewLaunchDownload()
    {
        SetBusy(true, "Descargando mapa");
        _launchDownload = new LaunchDownloadInfo();
        _launchDownload.Update("Descargando mapa · 0/524288000 bytes", 0);
        const string progress = "Descargando mapa · 209715200/524288000 bytes";
        var detail = _launchDownload.Update(progress, 30);
        RenderLaunchSteps(_launchDownload.Steps);
        SetStatus(LauncherPresentation.ProgressStatus(progress), detail);
        Progress.IsIndeterminate = false;
        Progress.Value = .4;
    }

    internal Window CreateSessionsDialog(LocalSessions.Summary summary, string? player)
    {
        var body = new Grid { Margin = new Thickness(24, 18, 24, 20), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 15) };
        TextBlock Text(string text, double size, string color = "#F2EBDD") =>
            new() { Text = text, FontSize = size, Foreground = Brush(color), TextWrapping = TextWrapping.Wrap };
        heading.Children.Add(Text(string.IsNullOrWhiteSpace(player) ? "Perfil actual" : player, 13, "#B3AC9E"));
        var time = Text(LocalSessions.Duration(summary.Seconds), 29, "#E2C58B"); time.Margin = new Thickness(0, 4, 0, 2);
        heading.Children.Add(time);
        heading.Children.Add(Text($"Tiempo de juego · {summary.Played} sesiones iniciadas", 12, "#B3AC9E"));
        var label = Text("HISTORIAL DE SESIONES", 11, "#C6A362"); label.Margin = new Thickness(0, 18, 0, 0);
        heading.Children.Add(label); body.Children.Add(heading);
        var list = new StackPanel { Spacing = 6 };
        if (summary.History.Length == 0) list.Children.Add(Text("Todavía no hay sesiones guardadas para este perfil.", 13, "#B3AC9E"));
        foreach (var session in summary.History)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var entry = new StackPanel();
            entry.Children.Add(Text(session.Edition, 13));
            entry.Children.Add(Text($"{session.Started.ToLocalTime():g}  ·  {LocalSessions.Duration(session.Seconds)}", 11, "#B3AC9E"));
            row.Children.Add(entry);
            var status = Text(session.ExitCode is { } code && code != 0 ? $"{session.Result} ({code})" : session.Result, 12,
                session.Result == "Completado" ? "#A8C398" : "#E2C58B");
            status.Margin = new Thickness(10, 0, 0, 0); status.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(status, 1); row.Children.Add(status);
            list.Children.Add(new Border { Child = row, Padding = new Thickness(12, 8), Background = Brush("#1C1D18"),
                BorderBrush = Brush("#34352B"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) });
        }
        var scroll = new ScrollViewer { Content = list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); body.Children.Add(scroll);
        var dialog = CreateDialog("Tiempo de juego", body, 580, 470);
        var close = DialogButton("Cerrar", true); close.IsDefault = true; close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 12, 0, 0); close.Click += (_, _) => dialog.Close();
        Grid.SetRow(close, 2); body.Children.Add(close);
        return dialog;
    }
}
