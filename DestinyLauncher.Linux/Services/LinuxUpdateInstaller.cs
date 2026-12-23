using System.Diagnostics;
using DestinyLauncher.Services;

namespace DestinyLauncher.Linux;

internal static class LinuxUpdateInstaller
{
    internal const string PackageDirectory = "/opt/destiny-launcher";

    internal static bool IsPackage => OperatingSystem.IsLinux() && AppContext.BaseDirectory.TrimEnd('/') == PackageDirectory;

    internal static async Task InstallAsync(string package, LauncherRelease release, AppLogger log)
    {
        var start = new ProcessStartInfo("/usr/bin/pkexec")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("--disable-internal-agent");
        start.ArgumentList.Add(PackageDirectory + "/install-update");
        start.ArgumentList.Add(package);
        start.ArgumentList.Add(release.Sha256.ToLowerInvariant());
        start.ArgumentList.Add(release.Version.Replace("-beta.", "~beta."));
        using var process = Process.Start(start) ?? throw new InvalidOperationException("No se pudo iniciar la instalación.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var diagnostics = (await output + "\n" + await errors).Trim();
        try { log.Info($"Linux update {release.Version}: exit={process.ExitCode}\n{diagnostics}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (process.ExitCode == 126)
            throw new LinuxUpdateAuthorizationException("Se canceló la autorización. Pulsa Reintentar cuando quieras actualizar.");
        if (process.ExitCode == 127)
            throw new LinuxUpdateAuthorizationException("El sistema no pudo autorizar la instalación. Comprueba que tu sesión permite instalar software.");
        if (process.ExitCode != 0)
            throw new InvalidOperationException("No se pudo instalar la actualización. Si hay otra instalación en curso, espera a que termine y pulsa Reintentar. El detalle está en los registros del launcher.");
        // A successful APT transaction no longer needs the downloaded archive.
        try { File.Delete(package); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static void Restart()
    {
        var start = new ProcessStartInfo("/usr/bin/destiny-launcher") { UseShellExecute = false };
        start.ArgumentList.Add("--after-update");
        start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (App.DataRoot is { } root)
        {
            start.ArgumentList.Add("--data-root");
            start.ArgumentList.Add(root);
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Abre Destiny Launcher desde el menú de aplicaciones.");
    }
}

internal sealed class LinuxUpdateAuthorizationException(string message) : InvalidOperationException(message);
