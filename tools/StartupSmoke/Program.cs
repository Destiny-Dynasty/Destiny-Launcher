using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DestinyLauncher;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // Run the real App startup handler; invoke with --data-root to isolate it.
        var app = new App();
        app.InitializeComponent();
        var clock = Stopwatch.StartNew();
        double? introStart = null;
        double? mainStart = null;
        var overlap = false;
        var preparedWhileHidden = false;
        var failed = false;
        var animations = SystemParameters.ClientAreaAnimation;
        // Sample the source once per WPF render, not each frame dequeued during catch-up.
        var frameTimes = new List<double>();
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is not Window { Title: "Destiny · Iniciando", Content: Image image } intro) return;
            preparedWhileHidden = app.MainWindow is MainWindow { IsVisible: false } launcher
                && new System.Windows.Interop.WindowInteropHelper(launcher).Handle != IntPtr.Zero
                && launcher.FindName("PrimaryButton") is Button { IsArrangeValid: true, ActualWidth: > 0, ActualHeight: > 0 };
            var previous = image.Source;
            void Sample(object? sender, EventArgs args)
            {
                if (previous == image.Source) return;
                previous = image.Source;
                frameTimes.Add(clock.Elapsed.TotalMilliseconds);
            }
            intro.ContentRendered += (_, _) =>
            {
                if (frameTimes.Count > 0) return;
                frameTimes.Add(clock.Elapsed.TotalMilliseconds);
                CompositionTarget.Rendering += Sample;
            };
            intro.Closed += (_, _) => CompositionTarget.Rendering -= Sample;
        }));
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            var windows = app.Windows.Cast<Window>().ToArray();
            var intro = windows.FirstOrDefault(w => w.Title == "Destiny · Iniciando" && w.IsVisible);
            var main = windows.OfType<MainWindow>().FirstOrDefault(w => w.IsVisible);
            if (intro is not null) introStart ??= clock.Elapsed.TotalSeconds;
            if (intro is not null && main is not null) overlap = true;
            if (main is not null)
            {
                mainStart = clock.Elapsed.TotalSeconds;
                failed = overlap || (animations && (!preparedWhileHidden || introStart is null || mainStart - introStart < 2.9));
                timer.Stop();
                main.Close(); // Also verifies OnMainWindowClose terminates the real App.
            }
            else if (clock.Elapsed.TotalSeconds > 15)
            {
                failed = true;
                timer.Stop();
                app.Shutdown(1);
            }
        };
        timer.Start();
        var exit = app.Run();
        // 30 frames at 24 fps. Report cadence separately from the functional checks
        // so a busy test machine does not turn a timing fluctuation into a failure.
        var cadence = frameTimes.Count == 0 ? null : new
        {
            frames = frameTimes.Count,
            first1250ms = frameTimes.Count(t => t - frameTimes[0] < 1250),
            maxGapMs = Math.Round(frameTimes.Zip(frameTimes.Skip(1), (a, b) => b - a).DefaultIfEmpty().Max(), 1)
        };
        var result = new { animations, introStart, mainStart, preparedWhileHidden, overlap, exit, cadence, passed = !failed && mainStart is not null };
        var output = Path.GetFullPath("artifacts/startup-smoke");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "startup-result.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(result));
        return result.passed ? 0 : 1;
    }
}
