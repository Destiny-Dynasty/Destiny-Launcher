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
    private Window? _gameLinkAlert;

    internal void OpenSection(LauncherSection section)
    {
        if (_uiLifetime.IsCancellationRequested) return;
        if (_gameRunning)
        {
            _pendingSection = section;
            ShowGameLinkAlert();
            return;
        }
        if (_isBusy || _activeDialog is not null) { _pendingSection = section; return; }
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (section == LauncherSection.Sessions) { _ = ShowSessionsAsync(); return; }
        ShowPage(section switch { LauncherSection.Installation => "installation", LauncherSection.Settings => "settings", _ => "home" });
    }

    private void ShowGameLinkAlert()
    {
        if (_gameLinkAlert is { } visible)
        {
            visible.Activate();
            return;
        }

        var body = new StackPanel { Margin = new Thickness(26, 22, 26, 20) };
        body.Children.Add(new TextBlock
        {
            Text = LauncherLinks.GameRunningMessage, FontSize = 14, Foreground = Brush("#BDC2CD"), TextWrapping = TextWrapping.Wrap
        });
        var dialog = CreateDialog(LauncherLinks.GameRunningTitle, body, 476, 204, LauncherLinks.WarningGlyph);
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.ShowInTaskbar = true;
        dialog.Topmost = true;
        var dismiss = DialogButton("Entendido", true);
        dismiss.IsDefault = true;
        dismiss.HorizontalAlignment = HorizontalAlignment.Right;
        dismiss.Margin = new Thickness(0, 20, 0, 0);
        dismiss.Click += (_, _) => dialog.Close();
        body.Children.Add(dismiss);
        dialog.Closed += (_, _) =>
        {
            _gameLinkAlert = null;
            if (_activeDialog == dialog) _activeDialog = null;
        };
        _gameLinkAlert = dialog;
        dialog.Show();
    }

    private void SetPresence(string? text = null)
    {
        if (App.IsVisualAudit || _uiLifetime.IsCancellationRequested) return;
        var enabled = _launcher.Settings.DiscordRichPresence;
        _presence.Set(enabled, enabled ? text ?? _presence.Rules(_launcher.Paths).Launcher : "");
    }

    private void TryOpenPendingSection()
    {
        if (_isBusy || _activeDialog is not null || _pendingSection is not { } section) return;
        _pendingSection = null;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => OpenSection(section));
    }

    private void RenderLaunchSteps(LaunchStep[] steps)
    {
        if (!ReferenceEquals(LaunchStepRows.ItemsSource, steps)) LaunchStepRows.ItemsSource = steps;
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
        CancelDownloadButton.IsVisible = PauseDownloadButton.IsVisible = true;
        _launchDownload = new LaunchDownloadInfo();
        _launchDownload.Update("Descargando mapa · 0/524288000 bytes", 0);
        const string progress = "Descargando mapa · 209715200/524288000 bytes";
        PrimaryLabel.Text = LauncherPresentation.ProgressAction(progress);
        var detail = _launchDownload.Update(progress, 30);
        RenderLaunchSteps(_launchDownload.Steps);
        SetStatus(LauncherPresentation.ProgressStatus(progress), detail);
        Progress.IsIndeterminate = false;
        Progress.Value = .4;
    }

    internal Window CreateSessionsDialog(LocalSessions.Summary summary, string? player)
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var width = screen is null ? 760 : Math.Min(760, screen.WorkingArea.Width / screen.Scaling - 24);
        var height = screen is null ? 540 : Math.Min(540, screen.WorkingArea.Height / screen.Scaling - 24);
        var view = new SessionHistoryView { DataContext = new SessionHistoryPresentation(summary, player, EditionEmblem, _launcher.StaffVisible) };
        return CreateDialog("Tiempo de juego", view, width, height, SessionHistoryPresentation.ClockIcon);
    }
}
