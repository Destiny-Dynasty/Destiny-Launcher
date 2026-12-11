using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DestinyLauncher.Linux;
using DestinyLauncher.Services;

internal static class UpdateWindowAudit
{
    internal static int Run()
    {
        AvaloniaSynchronizationContext.InstallIfNeeded();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var exit = 1;
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                await CheckAsync();
                Console.WriteLine("PASS: release notes, cancel during download, authorization retry, protected installation and automatic restart.");
                exit = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { deadline.Cancel(); }
        });
        Dispatcher.UIThread.MainLoop(deadline.Token);
        return exit;
    }

    private static async Task CheckAsync()
    {
        var release = new LauncherRelease(1, "1.3.2", "linux-x64", "", 80 * 1024 * 1024, "", ["Nota de prueba"]);
        var downloadCancelled = false;
        var cancelled = new UpdateWindow(new Version(1, 3, 1), release,
            async (_, token) =>
            {
                try { await Task.Delay(Timeout.Infinite, token); }
                catch (OperationCanceledException) { downloadCancelled = true; throw; }
                throw new InvalidOperationException();
            }, _ => throw new InvalidOperationException("Installation ran after cancellation"), () => throw new InvalidOperationException("Unexpected restart"));
        cancelled.Show();
        var cancelClosed = Closed(cancelled);
        Click(cancelled, "UpdateButton");
        Click(cancelled, "CancelButton");
        await cancelClosed;
        Check(downloadCancelled && !cancelled.Restarted, "Cancel must stop the download before installation");

        var downloads = 0;
        var attempts = 0;
        var restarts = 0;
        var installed = new TaskCompletionSource();
        var window = new UpdateWindow(new Version(1, 3, 1), release,
            (progress, _) =>
            {
                downloads++;
                progress.Report(1);
                return Task.FromResult("verified.deb");
            }, package =>
            {
                Check(package == "verified.deb", "Installer must receive the verified download");
                if (++attempts == 1) throw new LinuxUpdateAuthorizationException("Autorización cancelada");
                return installed.Task;
            }, () => restarts++);
        window.Show();
        var upgraded = Closed(window);
        Check(window.FindControl<ItemsControl>("ChangelogItems")!.ItemsSource!.Cast<string>().SequenceEqual(release.Changelog!),
            "Dialog must show the changelog");
        Click(window, "UpdateButton");
        Check(window.FindControl<TextBlock>("Status")!.Text == "Autorización cancelada" && restarts == 0, "Authorization denial must allow retry");
        Click(window, "UpdateButton");
        window.Close();
        Check(window.IsVisible && downloads == 1 && attempts == 2 && restarts == 0, "Retry uses the verified download and closing does not interrupt apt");
        installed.SetResult();
        await upgraded;
        Check(window.Restarted && restarts == 1, "Successful installation restarts once");
    }

    private static Task Closed(Window window)
    {
        var completion = new TaskCompletionSource();
        window.Closed += (_, _) => completion.SetResult();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static void Click(Window window, string name)
        => window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
