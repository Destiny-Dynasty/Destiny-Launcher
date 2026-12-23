using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using DestinyLauncher.Services;

namespace DestinyLauncher.Linux;

internal partial class UpdateWindow : Window
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly LauncherRelease _release;
    private readonly Func<IProgress<double>, CancellationToken, Task<string>> _download;
    private readonly Func<string, Task> _install;
    private readonly Action _restart;
    private bool _downloading;
    private bool _installing;
    private bool _closeRequested;
    private bool _installed;
    private string? _downloadedPath;

    internal bool Restarted { get; private set; }

    internal UpdateWindow(Version current, LauncherRelease release,
        Func<IProgress<double>, CancellationToken, Task<string>> download, Func<string, Task> install, Action restart, int? currentBeta = null)
    {
        InitializeComponent();
        _release = release;
        _download = download;
        _install = install;
        _restart = restart;
        CurrentVersion.Text = "v" + new LauncherVersion(current, currentBeta);
        ReleaseVersion.Text = "Versión " + release.Version;
        if (release.IsBeta)
        {
            ReleaseVersion.FontSize = 23;
            CancelButton.Content = "Ahora no";
        }
        DownloadSize.Text = $"{release.Size / 1048576d:F1} MB";
        ChangelogItems.ItemsSource = release.Changelog ?? [];
        var hasNotes = release.Changelog is { Length: > 0 };
        ChangelogSection.IsVisible = hasNotes;
        UpdateHint.IsVisible = !hasNotes;
        Opened += (_, _) =>
        {
            if (Screens.ScreenFromWindow(this) is { } screen)
            {
                Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling - 24);
                Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling - 24);
            }
            UpdateButton.Focus();
        };
        Closed += (_, _) => _cancel.Dispose();
        Closing += (_, e) =>
        {
            if (!_downloading && !_installing) return;
            e.Cancel = true;
            if (!_downloading) return;
            _closeRequested = true;
            _cancel.Cancel();
        };
    }

    private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private async void Update_Click(object? sender, RoutedEventArgs e)
    {
        if (_downloading || _installing) return;
        UpdateButton.IsEnabled = false;
        ProgressSection.IsVisible = true;
        DownloadProgress.IsVisible = true;
        Status.Foreground = new SolidColorBrush(Color.Parse("#BDC2CD"));
        try
        {
            if (!_installed)
            {
                if (_downloadedPath is null)
                {
                    _downloading = true;
                    UpdateButton.Content = "Descargando…";
                    DownloadProgress.Value = 0;
                    Percentage.Text = "0 %";
                    Status.Text = "Descargando actualización…";
                    var progress = new Progress<double>(value =>
                    {
                        if (!_downloading || _closeRequested) return;
                        DownloadProgress.Value = value;
                        Percentage.Text = value.ToString("P0");
                    });
                    _downloadedPath = await _download(progress, _cancel.Token);
                    _cancel.Token.ThrowIfCancellationRequested();
                    _downloading = false;
                }
                _installing = true;
                UpdateButton.Content = "Instalando…";
                CancelButton.IsEnabled = CloseButton.IsEnabled = false;
                Status.Text = "Instalando versión " + _release.Version + "… Autoriza la instalación si el sistema te lo pide.";
                Percentage.Text = "";
                DownloadProgress.IsIndeterminate = true;
                await _install(_downloadedPath);
                _installed = true;
            }
            _restart();
            Restarted = true;
        }
        catch (OperationCanceledException) when (_closeRequested) { }
        catch (Exception ex)
        {
            if (_closeRequested) return;
            if (!_installed && ex is not LinuxUpdateAuthorizationException) _downloadedPath = null;
            Status.Text = _installed ? "La actualización se instaló. Pulsa Reiniciar o vuelve a abrir el launcher."
                : _installing || ex is InvalidDataException ? ex.Message
                : "No se pudo descargar la actualización. Comprueba la conexión y pulsa Reintentar.";
            Status.Foreground = new SolidColorBrush(Color.Parse("#E0A396"));
            DownloadProgress.IsIndeterminate = false;
            DownloadProgress.IsVisible = false;
            DownloadProgress.Value = 0;
            Percentage.Text = "";
            UpdateButton.Content = _installed ? "Reiniciar" : "Reintentar";
            UpdateButton.IsEnabled = CancelButton.IsEnabled = CloseButton.IsEnabled = true;
        }
        finally
        {
            _downloading = _installing = false;
            if (Restarted || _closeRequested) Close();
        }
    }
}
