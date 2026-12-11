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
        var footer = Get<Border>(owner, "StatusFooter");
        var steps = Get<ItemsControl>(owner, "LaunchStepRows");
        var rowHighlights = Descendants<Grid>(steps).Where(row => row.Name == "ActiveStepBackground").ToArray();
        Assert(rowHighlights.Length == 3 && !rowHighlights[0].IsVisible && rowHighlights[1].IsVisible && !rowHighlights[2].IsVisible,
            "Only the current download step is highlighted in the rendered timeline");
        Capture(owner, "windows-download");
        Capture(owner, "windows-download-panel", 1.5, footer);
        owner.Width = 760;
        owner.Height = 500;
        await Idle();
        var footerBounds = footer.TransformToAncestor(owner).TransformBounds(new Rect(footer.RenderSize));
        Assert(footerBounds.Bottom <= owner.ActualHeight && rowHighlights[1].IsVisible,
            "The complete download panel fits the compact launcher");
        Capture(owner, "windows-download-compact");
        owner.EndAuditProgress();
        owner.Width = 1000;
        owner.Height = 620;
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
