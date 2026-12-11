using System.Windows;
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

    internal void SetPresence(string? text = null)
    {
        if (_previewMode || _closed) return;
        var enabled = _config.DiscordRichPresence;
        _presence.Set(enabled, enabled ? text ?? _presence.Rules(_paths).Launcher : "");
    }

    private void RenderLaunchSteps(LaunchStep[] steps)
    {
        if (!ReferenceEquals(LaunchStepRows.ItemsSource, steps)) LaunchStepRows.ItemsSource = steps;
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
        var view = new SessionHistoryView(summary, player);
        DialogChrome.Create(dialog, "Tiempo de juego", view, 760, 540, SessionHistoryPresentation.ClockIcon);
        return dialog;
    }
}
