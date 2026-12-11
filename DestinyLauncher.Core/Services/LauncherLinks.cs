using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace DestinyLauncher.Services;

internal enum LauncherSection : byte { Home = 1, Installation, Settings, Sessions }

internal static class LauncherLinks
{
    internal const string BrowserOpenUrl = "https://destinydynasty.site/abrir-launcher?abrir=1";
    internal const string GameRunningTitle = "Minecraft en ejecución";
    internal const string GameRunningMessage = "Cierra Minecraft para acceder al launcher. La sección solicitada se abrirá cuando termine el juego.";
    internal const string WarningGlyph = "M12 3 L22 20 H2 Z M12 9 V13.5 M12 17 H12.1";

    internal static LauncherSection? Parse(string value) => value.ToLowerInvariant() switch
    {
        "destiny-launcher://inicio" or "destiny-launcher://inicio/" => LauncherSection.Home,
        "destiny-launcher://instalacion" or "destiny-launcher://instalacion/" => LauncherSection.Installation,
        "destiny-launcher://ajustes" or "destiny-launcher://ajustes/" => LauncherSection.Settings,
        "destiny-launcher://sesiones" or "destiny-launcher://sesiones/" => LauncherSection.Sessions,
        _ => null
    };

    internal static string Channel(string root)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (OperatingSystem.IsWindows()) path = path.ToUpperInvariant();
        return "destiny-launcher-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName + "\n" + path)))[..32];
    }

    internal static async Task<bool> ForwardAsync(string name, LauncherSection section)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeout.Token);
            await pipe.WriteAsync(new[] { (byte)section }, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { return false; }
    }

    internal static async Task ListenAsync(string name, Action<LauncherSection> open, CancellationToken token)
    {
        var bytes = new byte[1];
        try
        {
            while (!token.IsCancellationRequested)
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    if (await pipe.ReadAsync(bytes, timeout.Token).ConfigureAwait(false) == 1 && Enum.IsDefined((LauncherSection)bytes[0]))
                        open((LauncherSection)bytes[0]);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (IOException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { }
    }
}
