using System.Configuration;
using System.Data;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

namespace DestinyLauncher;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private Mutex? _instance;
    private readonly CancellationTokenSource _linkLifetime = new();
    private async void Application_Startup(object sender, StartupEventArgs e)
    {
        if (e.Args.Length == 2 && e.Args[0] == "--uninstall-handoff" && int.TryParse(e.Args[1], out var parentId))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                try { using var parent = System.Diagnostics.Process.GetProcessById(parentId); await parent.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
                catch (ArgumentException) { }
                var executable = DestinyLauncher.MainWindow.FindInstalledUninstaller();
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory });
            }
            catch (Exception ex) { MessageBox.Show("No se pudo abrir el desinstalador: " + ex.Message, "Destiny Launcher"); }
            Shutdown();
            return;
        }
        if (e.Args.Length == 1 && e.Args[0] == "--uninstall-complete")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            new FarewellWindow().ShowDialog();
            Shutdown();
            return;
        }
        if (e.Args.Length == 2 && e.Args[0].Equals("--render-preview", StringComparison.OrdinalIgnoreCase))
        {
            await RenderPreviewAsync(e.Args[1], includePlayerSkin: false);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0].Equals("--render-preview-skin", StringComparison.OrdinalIgnoreCase))
        {
            await RenderPreviewAsync(e.Args[1], includePlayerSkin: true);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0].Equals("--render-preview-compact", StringComparison.OrdinalIgnoreCase))
        {
            await RenderPreviewAsync(e.Args[1], includePlayerSkin: false, previewWidth: 820, previewHeight: 560);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0].Equals("--render-settings-preview", StringComparison.OrdinalIgnoreCase))
        {
            RenderSettingsPreview(e.Args[1]);
            Shutdown();
            return;
        }
        if (e.Args.Length == 2 && e.Args[0].Equals("--render-settings-preview-compact", StringComparison.OrdinalIgnoreCase))
        {
            RenderSettingsPreview(e.Args[1], 820, 560);
            Shutdown();
            return;
        }
        if (e.Args.Length == 2 && e.Args[0].Equals("--render-profile-preview", StringComparison.OrdinalIgnoreCase))
        {
            RenderProfilePreview(e.Args[1]);
            Shutdown();
            return;
        }

        var uninstall = e.Args.FirstOrDefault() == "--uninstall";
        var section = e.Args.Length == 1 ? LauncherLinks.Parse(e.Args[0]) : null;
        string[] arguments = section is not null ? [] : uninstall ? e.Args.Skip(1).ToArray() : e.Args;
        if (!LauncherStartupOptions.TryParse(arguments, out var startup)) { Shutdown(2); return; }
        var installation = LauncherInstallation.Read(AppContext.BaseDirectory);
        var dataRoot = startup.DataRoot ?? installation?.DataRoot;
#if PORTABLE_TEST
        dataRoot = startup.DataRoot ?? Path.Combine(AppContext.BaseDirectory, "datos-prueba");
#endif
        if (SisuExperiment.UsesIsolatedData && dataRoot is null)
            dataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DestinyLauncher-SisuExperiment");
        // Installed sessions use the same mutex even when shortcuts specify the default data root.
        var defaultRoot = new LauncherPaths().Root;
        if (dataRoot is not null && Path.GetFullPath(dataRoot).Equals(defaultRoot, StringComparison.OrdinalIgnoreCase)) dataRoot = null;
        var mutexRoot = dataRoot is not null && !Path.GetFullPath(dataRoot).Equals(defaultRoot, StringComparison.OrdinalIgnoreCase) ? dataRoot : null;
        var linkName = LauncherLinks.Channel(mutexRoot ?? defaultRoot);
        _instance = new Mutex(false, LauncherInstallation.MutexName(mutexRoot), out var firstInstance);
        if (!firstInstance)
        {
            if (section is { } destination && await LauncherLinks.ForwardAsync(linkName, destination)) { Shutdown(); return; }
            MessageBox.Show("Cierra Destiny Launcher antes de continuar.", "Destiny Launcher", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(1); return;
        }
        if (uninstall)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var paths = new LauncherPaths(dataRoot); paths.Ensure();
            var data = new InstallationDataService(paths);
            try { if (File.Exists(paths.ConfigFile)) data.RegisterConfigured(new ConfigService(paths).Load().InstallDirectory); }
            catch (Exception ex) { MessageBox.Show("No se pudo registrar la instalación: " + ex.Message, "Destiny Launcher"); }
            var dialog = new UninstallDialog(data);
            Shutdown(dialog.ShowDialog() == true ? 0 : 1); return;
        }
        // Closing the temporary intro must not shut down the application before
        // the real main window exists. Preview commands above remain unchanged.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        IntroWindow? intro = null;
        try
        {
            // Decode the first frame while WPF builds the launcher. Both windows share
            // the dispatcher, so finish the synchronous XAML load before starting the clock.
            var preparingIntro = SystemParameters.ClientAreaAnimation ? IntroWindow.CreateAsync() : null;
            var launcher = new MainWindow(dataRoot: dataRoot, initialEdition: startup.Edition);
            MainWindow = launcher;
            if (preparingIntro is not null)
            {
                try { intro = await preparingIntro; }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Intro omitida: {ex}"); }
            }

            if (intro is not null)
            {
                launcher.PrepareForIntro();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                if (!await intro.PlayAsync(launcher.IntroSoundEnabled))
                {
                    launcher.Close();
                    Shutdown();
                    return;
                }
            }

            ShutdownMode = ShutdownMode.OnMainWindowClose;
            if (intro is null) launcher.Show();
            else
            {
                await intro.RevealAsync(launcher);
                if (!launcher.IsVisible) { Shutdown(); return; }
            }
#if PORTABLE_TEST
            if (intro is not null)
            {
                try { new AppLogger(launcher.DataPaths).Info(intro.PlaybackSummary()); }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); }
            }
#endif
            launcher.SetPresence();
            _ = LauncherLinks.ListenAsync(linkName,
                next => Dispatcher.BeginInvoke(() => launcher.OpenSection(next)), _linkLifetime.Token);
            if (section is { } destination) launcher.OpenSection(destination);
        }
        finally { intro?.Close(); }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _linkLifetime.Cancel();
        _linkLifetime.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private async Task RenderPreviewAsync(string outputPath, bool includePlayerSkin, int previewWidth = 1000, int previewHeight = 620)
    {
        var window = new MainWindow(previewMode: true, loadRemoteSkinInPreview: includePlayerSkin)
        {
            WindowState = WindowState.Normal,
            Width = previewWidth,
            Height = previewHeight,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000
        };
        try
        {
            window.Show();
            if (includePlayerSkin)
                await Task.WhenAny(window.PlayerHeadLoadTask, Task.Delay(TimeSpan.FromSeconds(9)));

            window.Measure(new Size(previewWidth, previewHeight));
            window.Arrange(new Rect(0, 0, previewWidth, previewHeight));
            window.UpdateLayout();

            var bitmap = new RenderTargetBitmap(previewWidth, previewHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            using var stream = File.Create(outputPath);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
        }
        finally
        {
            window.Close();
            Shutdown();
        }
    }

    private static void RenderSettingsPreview(string outputPath, int width = 1000, int height = 620)
    {
        var window = new MainWindow(previewMode: true, startOnSettingsPage: true);
        RenderDialog(window, outputPath, width, height);
    }

    private static void RenderProfilePreview(string outputPath) => RenderDialog(new ProfileDialog("Shady935"), outputPath, 450, 326);

    private static void RenderDialog(Window dialog, string outputPath, int width, int height)
    {
        dialog.Width = width;
        dialog.Height = height;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.ShowInTaskbar = false;
        dialog.ShowActivated = false;
        dialog.Left = -32000;
        dialog.Top = -32000;
        dialog.Show();
        dialog.Measure(new Size(width, height));
        dialog.Arrange(new Rect(0, 0, width, height));
        dialog.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(dialog);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        using var stream = File.Create(outputPath);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
        dialog.Close();
    }
}

