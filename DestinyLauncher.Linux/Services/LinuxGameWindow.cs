using System.Diagnostics;
using DestinyLauncher.Models;

namespace DestinyLauncher.Linux;

/// <summary>Monitor the Java child during startup only. Never target another running game.</summary>
internal static class LinuxGameWindow
{
    private const string Wmctrl = "/usr/bin/wmctrl";

    internal static async Task<bool> WaitAsync(Process game, GameWindowMode mode, string directory, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var x11 = File.Exists(Wmctrl) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));
        var log = Path.Combine(directory, "logs", "latest.log");
        var started = game.StartTime.ToUniversalTime();
        while (!game.HasExited && clock.Elapsed < TimeSpan.FromMinutes(3))
        {
            token.ThrowIfCancellationRequested();
            if (x11)
            {
                var windows = await RunAsync(token, "-lpG");
                if (windows is null) x11 = false;
                else if (FindWindow(windows, game.Id) is { } id && !game.HasExited)
                {
                    if (mode == GameWindowMode.Maximized)
                    {
                        await Task.Delay(500, token);
                        if (!game.HasExited && FindWindow(await RunAsync(token, "-lpG") ?? "", game.Id) == id)
                            await RunAsync(token, "-i", "-r", id, "-b", "add,maximized_vert,maximized_horz");
                    }
                    return !game.HasExited;
                }
            }
            // Wayland compositors may not expose the window list. Only accept signals
            // written since this JVM started and after the graphics context exists.
            if ((!x11 || clock.Elapsed.TotalSeconds >= 8) && HasRenderer(log, started)) return true;
            await Task.Delay(350, token);
        }
        return false;
    }

    internal static string? FindWindow(string windows, int pid)
    {
        foreach (var line in windows.Split('\n'))
        {
            var fields = line.Split(' ', 8, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 7 && int.TryParse(fields[2], out var owner) && owner == pid
                && int.TryParse(fields[5], out var width) && width >= 320
                && int.TryParse(fields[6], out var height) && height >= 180)
                return fields[0];
        }
        return null;
    }

    private static async Task<string?> RunAsync(CancellationToken token, params string[] args)
    {
        var info = new ProcessStartInfo(Wmctrl) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        try
        {
            using var process = Process.Start(info);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill();
                await process.WaitForExitAsync();
                token.ThrowIfCancellationRequested();
                return null;
            }
            await errors;
            return process.ExitCode == 0 ? await output : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return null; }
    }

    private static bool HasRenderer(string path, DateTime started)
    {
        try
        {
            if (File.GetLastWriteTimeUtc(path) < started) return false;
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = Math.Max(0, stream.Length - 65536);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
                if (line.Contains("Render thread") && (line.Contains("OpenAL initialized") ||
                    line.Contains("Sound engine started") || line.Contains("atlas.png"))) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }
}
