using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DestinyLauncher;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

internal static partial class Program
{
    private static async Task AuditAnonymousInstall()
    {
        var root = Path.GetFullPath(Path.Combine(_output, "lite-" + Guid.NewGuid().ToString("N")));
        if (Directory.Exists(root) || Path.GetDirectoryName(root) != Path.TrimEndingDirectorySeparator(_output))
            throw new InvalidOperationException("Expected a new test folder.");
        var paths = new LauncherPaths(root);
        var config = new ConfigService(paths);
        config.Save(new LauncherConfig { InstallDirectory = paths.GameDirectory, DiscordRichPresence = false,
            SelectedEdition = PackEdition.DestinyLite, IntroSoundEnabled = false });
        var window = new MainWindow(dataRoot: root, initialEdition: PackEdition.DestinyLite)
            { ShowActivated = false, ShowInTaskbar = false, Left = -32000, Top = -32000, WindowStartupLocation = WindowStartupLocation.Manual };
        var prompted = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            foreach (var dialog in window.OwnedWindows.OfType<ProfileDialog>().ToArray())
            {
                prompted = true;
                dialog.Close();
            }
        };
        var primary = Get<Button>(window, "PrimaryButton");
        var install = Get<Button>(window, "InstallPrimaryButton");
        var label = Get<TextBlock>(window, "PrimaryLabel");
        try
        {
            window.Show();
            timer.Start();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            while (!primary.IsEnabled || label.Text == "COMPROBANDO…") await Task.Delay(100, timeout.Token);
            Assert(label.Text == "INSTALAR", "Clean installation offers Install");
            primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(install.IsVisible && !prompted, "Install opens the edition chooser without credentials");
            install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!primary.IsEnabled) await Task.Delay(100, timeout.Token);
            Assert(!prompted && string.IsNullOrEmpty(config.Load().PlayerName), "Install completes without a username");
            Assert(label.Text == "JUGAR", "Expected JUGAR, got " + label.Text + " " + Get<TextBlock>(window, "StatusDetail").Text);
            Assert(!File.Exists(Path.Combine(root, "sessions.json")), "Installing never records a game session");
            Capture(window, "installed-lite");
            primary.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(prompted && label.Text == "JUGAR", "Play asks for a nickname and cancelling does not start Minecraft");
        }
        finally
        {
            timer.Stop();
            window.Close();
            if (!window.IsVisible)
            {
                InstallationDataService.RejectLinks(root);
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
