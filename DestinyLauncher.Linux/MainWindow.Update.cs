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

    private bool _checkingLauncher;
    private async Task CheckLauncherUpdateAsync(bool manual = false)
    {
        if (App.IsLocalTestBuild || !LinuxUpdateInstaller.IsPackage || _checkingLauncher) return;
        var platform = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "linux-x64",
            Architecture.Arm64 => "linux-arm64",
            _ => null
        };
        if (platform is null) return;
        _checkingLauncher = true;
        try
        {
            using var updater = new LauncherUpdateService(_launcher.Paths, new HttpClient(), LauncherUpdateService.PublicKey(),
                LauncherVersion.Installed.Number, Environment.ProcessPath!, platform, LauncherVersion.Installed.Beta);
            var beta = _launcher.Settings.BetaUpdates;
            var release = await updater.CheckAsync(_uiLifetime.Token, beta);
            if (_uiLifetime.IsCancellationRequested) return;
            if (release is null)
            {
                if (manual) SetStatus("El launcher está actualizado", $"Tienes la versión {updater.CurrentVersion}.");
                return;
            }
            // Keep a verified offer while the user edits settings, plays or finishes a dialog.
            while (_isBusy || _activeDialog is not null || _page == "settings" || !IsActive ||
                WindowFrame.Opacity < .99 || ProfileButton.ContextMenu?.IsOpen == true || GameOptionsButton.ContextMenu?.IsOpen == true)
                await Task.Delay(500, _uiLifetime.Token);
            _uiLifetime.Token.ThrowIfCancellationRequested();
            if (beta != _launcher.Settings.BetaUpdates) return;
            var log = new AppLogger(_launcher.Paths);
            var dialog = new UpdateWindow(updater.CurrentVersion.Number, release,
                (progress, token) => updater.DownloadAsync(release, progress, token),
                package => LinuxUpdateInstaller.InstallAsync(package, release, log),
                LinuxUpdateInstaller.Restart, updater.CurrentVersion.Beta);
            await ShowOwnedDialogAsync(dialog);
            if (dialog.Restarted) Close();
        }
        catch (OperationCanceledException) when (_uiLifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_uiLifetime.IsCancellationRequested)
                SetStatus("No se pudo comprobar o descargar la actualización", ex.Message, true);
        }
        finally { _checkingLauncher = false; }
    }
}
