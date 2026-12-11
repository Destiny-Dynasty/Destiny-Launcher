using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DestinyLauncher.Services;

/// <summary>Receives activity from the Java process over loopback. Coordinates are used only for local zone matching.</summary>
internal sealed partial class MinecraftPresenceSignal(UdpClient listener, string token, MinecraftPresenceSignal.Zone[] zones) : IDisposable
{
    internal const string EnvironmentKey = "DESTINY_LAUNCHER_ACTIVITY";
    internal const string GameActivity = "En Minecraft";
    private const int MaxSignalBytes = 224;
    private readonly CancellationTokenSource _stop = new();
    private Task? _observer;

    internal sealed record Zone(string Dimension, string Name, int? MinX, int? MaxX, int? MinZ, int? MaxZ, int? MinY, int? MaxY)
    {
        internal bool Contains(string dimension, int x, int y, int z) => Dimension == dimension
            && x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ
            && (MinY is null || y >= MinY) && (MaxY is null || y <= MaxY);
    }

    internal static MinecraftPresenceSignal? Attach(ProcessStartInfo java, LauncherPaths paths, bool enabled)
    {
        java.Environment.Remove(EnvironmentKey);
        if (!enabled) return null;
        try
        {
            var zones = ReadZones(paths);
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var listener = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;
            java.Environment[EnvironmentKey] = $"{port.ToString(CultureInfo.InvariantCulture)}:{token}";
            return new MinecraftPresenceSignal(listener, token, zones);
        }
        catch (SocketException) { return null; }
    }

    internal void Observe(Action<string> update)
    {
        if (_observer is not null) return;
        var cancellation = _stop.Token;
        var progress = new Progress<string>(text => { if (!cancellation.IsCancellationRequested) update(text); });
        _observer = Task.Run(() => WatchAsync(progress, cancellation));
    }

    private async Task WatchAsync(IProgress<string> progress, CancellationToken cancellation)
    {
        var prefix = Encoding.ASCII.GetBytes(token + "|");
        string? lastActivity = null;
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var packet = await listener.ReceiveAsync(cancellation).ConfigureAwait(false);
                var data = packet.Buffer;
                if (data.Length <= prefix.Length || data.Length > MaxSignalBytes
                    || !CryptographicOperations.FixedTimeEquals(data.AsSpan(0, prefix.Length), prefix)) continue;
                var activity = FormatActivity(Encoding.ASCII.GetString(data, prefix.Length, data.Length - prefix.Length), zones);
                if (activity is null || lastActivity == activity) continue;
                lastActivity = activity;
                progress.Report(activity);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    [GeneratedRegex(@"\A[a-z0-9_.-]+:[a-z0-9_/.-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex RegistryKey();

    internal static string? FormatActivity(string value, IReadOnlyList<Zone> zones)
    {
        if (value == "menu") return "En el menú";
        if (value.Length > MaxSignalBytes) return null;
        var fields = value.Split('|');
        if (fields.Length != 4 || !RegistryKey().IsMatch(fields[0])
            || !int.TryParse(fields[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
            || !int.TryParse(fields[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y)
            || !int.TryParse(fields[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var z)) return null;

        var key = fields[0];
        var zone = zones.FirstOrDefault(zone => zone.Contains(key, x, y, z));
        if (zone is not null) return "Explorando " + zone.Name;
        return key switch
        {
            "minecraft:overworld" => "Explorando la Superficie",
            "minecraft:the_nether" => "Explorando el Nether",
            "minecraft:the_end" => "Explorando el End",
            _ when key.StartsWith("destinydynasty:", StringComparison.Ordinal) && !key.Contains('/') && key.Length <= 90 =>
                "Explorando " + CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key["destinydynasty:".Length..].Replace('_', ' ')),
            _ => GameActivity
        };
    }

    private static Zone[] ReadZones(LauncherPaths paths)
    {
        var file = Path.Combine(paths.GameDirectory, "config", "destinydynasty", "launcher-presence-zones.json");
        try
        {
            InstallationDataService.RejectLinks(file);
            if (!File.Exists(file)) return [];
            using var stream = File.OpenRead(file);
            if (stream.Length > 256 * 1024) return [];
            var entries = JsonSerializer.Deserialize<Zone[]>(stream, JsonSerializerOptions.Web) ?? [];
            return entries.Take(512).Where(zone => zone is not null && zone.Dimension is { Length: <= 128 }
                && RegistryKey().IsMatch(zone.Dimension) && zone.Name is { Length: > 0 and <= 64 }
                && !string.IsNullOrWhiteSpace(zone.Name) && !zone.Name.Any(char.IsControl)
                && zone.MinX is not null && zone.MaxX is not null && zone.MinZ is not null && zone.MaxZ is not null
                && zone.MinX <= zone.MaxX && zone.MinZ <= zone.MaxZ
                && (zone.MinY is null || zone.MaxY is null || zone.MinY <= zone.MaxY)).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return []; }
    }

    internal void Stop() => _stop.Cancel();

    public void Dispose()
    {
        Stop();
        listener.Dispose();
        _stop.Dispose();
    }
}
