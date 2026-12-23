using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DestinyLauncher.Services;

namespace DestinyLauncher.Linux;

public sealed partial class App : Application
{
    internal static bool IsLocalTestBuild
    {
        get
        {
#if LOCAL_TEST_BUILD
            return true;
#else
            return false;
#endif
        }
    }
    internal static string? SetupPackage { get; set; }
    internal static string? DataRoot { get; set; }
    internal static LauncherSection? InitialSection { get; set; }
    internal static string? LinkName { get; set; }
    internal static DestinyLauncher.Models.PackEdition? InitialEdition { get; set; }
    internal static string? ExportPath { get; set; }
    internal static string ExportPage { get; set; } = "home";
    internal static bool StaticPreview { get; set; }
    internal static double ExportWidth { get; set; } = 1000;
    internal static double ExportHeight { get; set; } = 620;
    internal static bool IsVisualAudit => ExportPath is not null;

    public override void Initialize() { AvaloniaXamlLoader.Load(this); UiMotion.Initialize(); }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (SetupPackage is { } package) desktop.MainWindow = new SetupWindow(package);
            else if (IsVisualAudit) desktop.MainWindow = new MainWindow(DataRoot);
            else
            {
                var service = new LinuxLauncherService(DataRoot);
                try
                {
                    var intro = new IntroWindow(service.Settings.IntroSoundEnabled, () =>
                    {
                        var launcher = new MainWindow(DataRoot, service);
                        desktop.MainWindow = launcher;
                        var surface = (Avalonia.Controls.Control)launcher.Content!;
                        surface.Opacity = 0;
                        launcher.Show();
                        ConnectLinks(launcher);
                        return surface;
                    });
                    desktop.MainWindow = intro;
                    intro.Closed += (_, _) => { if (desktop.MainWindow == intro) service.Dispose(); };
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine($"Intro omitida: {ex}");
                    desktop.MainWindow = new MainWindow(DataRoot, service);
                    ((MainWindow)desktop.MainWindow).Opened += (sender, _) => ConnectLinks((MainWindow)sender!);
                }
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static void ConnectLinks(MainWindow launcher)
    {
        var stop = new CancellationTokenSource();
        launcher.Closed += (_, _) => { stop.Cancel(); stop.Dispose(); };
        if (LinkName is { } name)
            _ = LauncherLinks.ListenAsync(name, section => Dispatcher.UIThread.Post(() => launcher.OpenSection(section)), stop.Token);
        if (InitialSection is { } initial) launcher.OpenSection(initial);
    }
}
