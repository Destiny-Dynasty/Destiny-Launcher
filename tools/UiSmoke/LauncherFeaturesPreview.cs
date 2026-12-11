using System.Windows;
using System.Windows.Controls;
using DestinyLauncher;
using DestinyLauncher.Services;

internal static partial class Program
{
    private static async Task CaptureLauncherFeatures()
    {
        var owner = new MainWindow(previewMode: true, dataRoot: System.IO.Path.Combine(_output, "fixture"))
        { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        owner.Show();
        await Idle();
        owner.OpenSection(LauncherSection.Settings);
        await Task.Delay(300);
        Assert(Get<ContentControl>(owner, "SettingsPageHost").IsVisible, "Settings deep link opens the settings page");
        Capture(owner, "windows-presence-settings");
        owner.OpenSection(LauncherSection.Home);
        owner.PreviewLaunchDownload();
        await Task.Delay(300);
        Capture(owner, "windows-download");
        owner.EndAuditProgress();
        var now = DateTimeOffset.Now;
        var summary = new LocalSessions.Summary(8750, 5, [
            new(Guid.NewGuid(), "", "Destiny", now.AddHours(-1), 3550, "Completado", 0),
            new(Guid.NewGuid(), "", "Destiny Lite", now.AddDays(-1), 5200, "Completado", 0),
            new(Guid.NewGuid(), "", "Destiny", now.AddDays(-2), 12, "Error de arranque", 1)]);
        var dialog = owner.CreateSessionsDialog(summary, "Jugador");
        dialog.Show();
        await Task.Delay(350);
        Capture(dialog, "windows-sessions");
        dialog.Close();
        owner.Close();
    }
}
