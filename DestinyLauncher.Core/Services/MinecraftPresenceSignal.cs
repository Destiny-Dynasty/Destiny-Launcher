using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace DestinyLauncher.Services;

/// <summary>Receives activity from the Java process over loopback. Coordinates are used only for local zone matching.</summary>
internal sealed class MinecraftPresenceSignal(UdpClient listener, string token) : IDisposable
{
    internal const string EnvironmentKey = "DESTINY_LAUNCHER_ACTIVITY";
    private const int MaxSignalBytes = 224;
    private readonly CancellationTokenSource _stop = new();
    private Task? _observer;

    internal static MinecraftPresenceSignal? Attach(ProcessStartInfo java, bool enabled)
    {
        java.Environment.Remove(EnvironmentKey);
        if (!enabled) return null;
        try
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var listener = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;
            java.Environment[EnvironmentKey] = $"{port.ToString(CultureInfo.InvariantCulture)}:{token}";
            return new MinecraftPresenceSignal(listener, token);
        }
        catch (SocketException) { return null; }
    }

    internal void Observe(DiscordPresenceRules rules, Action<string> update)
    {
        if (_observer is not null) return;
        var cancellation = _stop.Token;
        var progress = new Progress<string>(text => { if (!cancellation.IsCancellationRequested) update(text); });
        _observer = Task.Run(() => WatchAsync(rules, progress, cancellation));
    }

    private async Task WatchAsync(DiscordPresenceRules rules, IProgress<string> progress, CancellationToken cancellation)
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
                var activity = FormatActivity(Encoding.ASCII.GetString(data, prefix.Length, data.Length - prefix.Length), rules);
                if (activity is null || lastActivity == activity) continue;
                lastActivity = activity;
                progress.Report(activity);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    internal static string? FormatActivity(string value, DiscordPresenceRules rules)
    {
        if (value == "menu") return rules.Menu;
        if (value.Length > MaxSignalBytes) return null;
        var fields = value.Split('|');
        if (fields.Length != 4 || !DiscordPresenceRules.RegistryKey().IsMatch(fields[0])
            || !int.TryParse(fields[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
            || !int.TryParse(fields[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y)
            || !int.TryParse(fields[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var z)) return null;

        return rules.ForPosition(fields[0], x, y, z);
    }

    internal void Stop() => _stop.Cancel();

    public void Dispose()
    {
        Stop();
        listener.Dispose();
        _stop.Dispose();
    }
}
