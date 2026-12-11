using System.Runtime.InteropServices;
using DestinyLauncher.Services;

namespace DestinyLauncher.Linux;

public sealed partial class MainWindow
{
    private Task ShowUpdatePreviewAsync()
    {
        var release = new LauncherRelease(1, "1.3.1", "linux-x64", "", 86_400_000, "",
            ["Recuperación automática del registro del modpack.", "Actualizaciones de Linux instaladas desde el launcher."]);
        var dialog = new UpdateWindow(new Version(1, 3, 0), release,
            (_, _) => Task.FromCanceled<string>(new CancellationToken(true)),
            _ => Task.CompletedTask, () => { });
        _activeDialog = dialog;
        return ShowOwnedDialogAsync(dialog);
    }

    private async Task CheckLauncherUpdateAsync()
    {
        if (App.IsLocalTestBuild) return;
        if (!OperatingSystem.IsLinux() || AppContext.BaseDirectory.TrimEnd('/') != LinuxUpdateInstaller.PackageDirectory) return;
        var platform = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "linux-x64",
            Architecture.Arm64 => "linux-arm64",
            _ => null
        };
        if (platform is null) return;
        try
        {
            using var updater = new LauncherUpdateService(_launcher.Paths, new HttpClient(), LauncherUpdateService.PublicKey(),
                typeof(MainWindow).Assembly.GetName().Version!, Environment.ProcessPath!, platform);
            var release = await updater.CheckAsync(_uiLifetime.Token);
            if (release is null || _uiLifetime.IsCancellationRequested) return;
            // Avoid interrupting a game, settings edit or another dialog. The next launch retries.
            if (_isBusy || _activeDialog is not null || _page == "settings") return;
            var log = new AppLogger(_launcher.Paths);
            var dialog = new UpdateWindow(updater.CurrentVersion, release,
                (progress, token) => updater.DownloadAsync(release, progress, token),
                package => LinuxUpdateInstaller.InstallAsync(package, release, log),
                LinuxUpdateInstaller.Restart);
            _activeDialog = dialog;
            await ShowOwnedDialogAsync(dialog);
            if (dialog.Restarted) Close();
        }
        catch (OperationCanceledException) when (_uiLifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_uiLifetime.IsCancellationRequested)
                SetStatus("No se pudo comprobar o descargar la actualización", ex.Message, true);
        }
    }
}
