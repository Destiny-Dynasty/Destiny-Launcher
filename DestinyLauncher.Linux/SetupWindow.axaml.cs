using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DestinyLauncher.Linux;

internal partial class SetupWindow : Window
{
    private readonly string _package;
    private readonly string _version = DestinyLauncher.Services.LauncherVersion.Installed.ToString();
    private bool _installing, _installed;

    internal SetupWindow(string package)
    {
        InitializeComponent();
        _package = package;
        VersionText.Text = $"DESTINY LAUNCHER   /   {_version}   ·   LINUX";
        Closing += (_, e) => e.Cancel = _installing;
        if (Screens.Primary is { } screen)
        {
            var scale = Math.Min(1, Math.Min(screen.WorkingArea.Width / 840d, screen.WorkingArea.Height / 520d) / screen.Scaling);
            Width = 840 * scale;
            Height = 520 * scale;
        }
    }

    private void Drag(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private void Exit(object? sender, RoutedEventArgs e) => Close();
    private void Minimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Details(object? sender, RoutedEventArgs e) => DetailPanel.IsVisible = !DetailPanel.IsVisible;

    private static async Task<(int Code, string Output)> RunAsync(string file, params string[] arguments)
    {
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = "/"
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException($"No se pudo iniciar {file}.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, (await output + "\n" + await error).Trim());
    }

    private async void Proceed(object? sender, RoutedEventArgs e)
    {
        if (_installing) return;
        DetailsButton.IsVisible = false;
        if (_installed)
        {
            // Ask the wrapper to launch only after this temporary process exits.
            if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
                desktop.Shutdown(10);
            return;
        }
        _installing = true;
        ExitButton.IsEnabled = ActionButton.IsEnabled = false;
        Busy.IsVisible = Busy.IsIndeterminate = true;
        ActionText.Text = "Instalando…";
        Message.Text = "Autoriza la instalación y espera mientras Linux prepara los componentes.";
        try
        {
            var result = await RunAsync("/usr/bin/pkexec", "--disable-internal-agent", "/usr/bin/apt-get", "-y", "--no-remove",
                "-o", "DPkg::Lock::Timeout=30", "install", _package);
            if (result.Code is 126 or 127)
            {
                Message.Text = "No se autorizó la instalación. Puedes volver a intentarlo.";
                Log.Text = result.Output;
                DetailsButton.IsVisible = result.Output.Length > 0;
                return;
            }
            if (result.Code != 0) throw new IOException(result.Output);
            var check = await RunAsync("/usr/bin/dpkg-query", "-W", "-f=${Status} ${Version}", "destiny-launcher");
            if (check.Code != 0 || check.Output != "install ok installed " + _version.Replace("-beta.", "~beta.") || !File.Exists("/usr/bin/destiny-launcher"))
                throw new IOException($"No se pudo confirmar la versión {_version}. " + check.Output);
            _installed = true;
            Message.Text = "Instalación completada. También puedes abrir Destiny desde el menú de aplicaciones.";
        }
        catch (Exception ex)
        {
            Message.Text = "No se pudo instalar Destiny. Revisa los detalles antes de reintentar.";
            Log.Text = ex.Message;
            DetailsButton.IsVisible = true;
        }
        finally
        {
            Busy.IsVisible = Busy.IsIndeterminate = _installing = false;
            ExitButton.IsEnabled = ActionButton.IsEnabled = true;
            ActionText.Text = _installed ? "Abrir launcher" : "Reintentar";
            AutomationProperties.SetName(ActionButton, ActionText.Text);
        }
    }
}
