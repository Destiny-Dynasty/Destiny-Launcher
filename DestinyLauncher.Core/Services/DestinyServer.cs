using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DnsClient;

namespace DestinyLauncher.Services;

internal sealed record ServerSettings(int SchemaVersion, string Address, int Port, bool AutoJoinEnabled, bool Maintenance)
{
    internal static ServerSettings Parse(byte[] bytes)
    {
        var value = JsonSerializer.Deserialize<ServerSettings>(bytes, JsonSerializerOptions.Web);
        if (value is not { SchemaVersion: 1, Port: >= 1 and <= 65535, Address.Length: > 0 and <= 253 } ||
            !value.Address.Contains('.') || !value.Address.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') ||
            !(IPAddress.TryParse(value.Address, out var address) ? address.ToString() == value.Address && DestinyServer.IsPublic(address)
                : Uri.CheckHostName(value.Address) == UriHostNameType.Dns))
            throw new InvalidDataException("Dirección del servidor no válida.");
        return value;
    }
}

internal record ServerStatus(string State, string Detail, string Color, string? Players = null, string? Latency = null, bool IsOnline = false)
{
    internal string Label => State + (Players is null ? "" : "  ·  " + Players) + (Latency is null ? "" : "  ·  " + Latency);
    internal static readonly ServerStatus Checking = new("Consultando…", "Consultando el servidor de Minecraft.", "#CED7E6");
    internal static readonly ServerStatus Unknown = new("Sin verificar", "No se pudo consultar el servidor.", "#CED7E6");
    internal static ServerStatus Offline(string host) => new("Offline", host + " · No se pudo conectar con Minecraft.", "#FF525C");
    internal static ServerStatus Maintenance(string host) => new("En mantenimiento", host + " · Entrada automática suspendida.", "#FFCB68");
    internal static ServerStatus Online(string host, int? online, int? max, long? milliseconds)
    {
        var players = online is null || max is null ? null : $"{online}/{max}";
        var latency = milliseconds is null ? null : $"{milliseconds} ms";
        return new("Online", host + (players is null ? "" : $" · {online} de {max} jugadores"), "#31F49C", players, latency, IsOnline: true);
    }
}

internal static class DestinyServer
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 4096 };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static ServerSettings? _recent;
    private static DateTime _next;

    internal static async Task<ServerSettings?> ReadAsync(LauncherPaths paths, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (DateTime.UtcNow < _next) return _recent;
            var file = Path.Combine(paths.Cache, "server.json");
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(3));
                using var response = await DestinyData.GetAsync(Client, new Uri(DestinyData.Root + "launcher/server.json"),
                    HttpCompletionOption.ResponseContentRead, deadline.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
                _recent = ServerSettings.Parse(bytes);
                _next = DateTime.UtcNow.AddMinutes(5);
                var temporary = file + "." + Guid.NewGuid().ToString("N");
                try
                {
                    await File.WriteAllBytesAsync(temporary, bytes, token).ConfigureAwait(false);
                    File.Move(temporary, file, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                finally { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException)
            {
                token.ThrowIfCancellationRequested();
                _next = DateTime.UtcNow.AddMinutes(1);
                _recent = await ReadCacheAsync(file, token).ConfigureAwait(false);
            }
            return _recent;
        }
        finally { Gate.Release(); }
    }

    internal static async Task<ServerSettings?> ReadCacheAsync(string file, CancellationToken token)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > 4096 || info.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1) || info.LastWriteTimeUtc > DateTime.UtcNow) return null;
            return ServerSettings.Parse(await File.ReadAllBytesAsync(file, token).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return null; }
    }

    internal static async Task WatchAsync(LauncherPaths paths, Func<bool> visible, Action<ServerStatus> show, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!visible()) { await Task.Delay(5000, token); continue; }
                var settings = await ReadAsync(paths, token);
                var status = settings is null ? ServerStatus.Unknown : await QueryAsync(settings, token);
                if (!token.IsCancellationRequested) show(status);
                await Task.Delay(TimeSpan.FromMinutes(1), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    internal static async Task<ServerStatus> QueryAsync(ServerSettings settings, CancellationToken token)
    {
        if (settings.Maintenance) return ServerStatus.Maintenance(settings.Address);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var contactingServer = false;
        try
        {
            var ct = timeout.Token;
            var host = settings.Address;
            var port = settings.Port;
            if (port == 25565 && !IPAddress.TryParse(host, out _))
            {
                // Follow Minecraft's SRV indirection without changing the public join address.
                var answer = await new LookupClient(new LookupClientOptions { Timeout = TimeSpan.FromSeconds(2), Retries = 0 })
                    .QueryAsync("_minecraft._tcp." + host, QueryType.SRV, cancellationToken: ct).ConfigureAwait(false);
                var srv = answer.Answers.SrvRecords().OrderBy(s => s.Priority).FirstOrDefault();
                if (srv != null) { host = srv.Target.Value.TrimEnd('.'); port = srv.Port; }
            }
            var addresses = (await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false)).Where(IsPublic).ToArray();
            if (addresses.Length == 0) return ServerStatus.Unknown;
            using var client = new TcpClient();
            contactingServer = true;
            await client.ConnectAsync(addresses, port, ct).ConfigureAwait(false);
            var stream = client.GetStream();
            return await ReadStatusAsync(stream, settings, ct).ConfigureAwait(false);
        }
        catch (SocketException ex) when (contactingServer && !token.IsCancellationRequested &&
            (ex.SocketErrorCode is SocketError.ConnectionRefused or SocketError.TimedOut))
        {
            return ServerStatus.Offline(settings.Address);
        }
        catch (OperationCanceledException) when (contactingServer && !token.IsCancellationRequested) { return ServerStatus.Offline(settings.Address); }
        catch (Exception) when (!token.IsCancellationRequested) { return ServerStatus.Unknown; }
    }

    internal static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        return b.Length == 16 ? (b[0] & 0xe0) == 0x20 :
            b[0] is not (0 or 10 or 127 or >= 224) && !(b[0] == 169 && b[1] == 254)
            && !(b[0] == 192 && b[1] == 168) && !(b[0] == 172 && b[1] is >= 16 and <= 31)
            && !(b[0] == 100 && b[1] is >= 64 and <= 127);
    }

    internal static async Task<ServerStatus> ReadStatusAsync(Stream stream, ServerSettings settings, CancellationToken token)
    {
        var (online, max) = await QueryStreamAsync(stream, settings.Address, settings.Port, token).ConfigureAwait(false);
        long? latency = null;
        // Some proxies close after status. Retain the count if a pong isn't available.
        try
        {
            byte[] ping = [9, 1, .. BitConverter.GetBytes(Stopwatch.GetTimestamp())];
            var pong = new byte[ping.Length];
            var clock = Stopwatch.StartNew();
            await stream.WriteAsync(ping, token).ConfigureAwait(false);
            await stream.ReadExactlyAsync(pong, token).ConfigureAwait(false);
            if (ping.AsSpan().SequenceEqual(pong)) latency = clock.ElapsedMilliseconds;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
        return ServerStatus.Online(settings.Address, online, max, latency);
    }

    // Minecraft Java Server List Ping. Only request status, never enter login.
    private static async Task<(int? Online, int? Max)> QueryStreamAsync(Stream stream, string address, int port, CancellationToken token)
    {
        using var packet = new MemoryStream();
        using var writer = new BinaryWriter(packet, Encoding.UTF8, true);
        writer.Write((byte)0);
        writer.Write7BitEncodedInt(763); // Minecraft 1.20.1
        writer.Write(address);
        writer.Write((byte)(port >> 8));
        writer.Write((byte)port);
        writer.Write((byte)1);
        using var request = new MemoryStream();
        using var frame = new BinaryWriter(request);
        frame.Write7BitEncodedInt((int)packet.Length);
        frame.Write(packet.ToArray());
        frame.Write((byte)1);
        frame.Write((byte)0);
        await stream.WriteAsync(request.ToArray(), token).ConfigureAwait(false);
        var length = 0;
        var one = new byte[1];
        for (int shift = 0; shift <= 14; shift += 7)
        {
            await stream.ReadExactlyAsync(one, token).ConfigureAwait(false);
            length |= (one[0] & 127) << shift;
            if (one[0] < 128) break;
        }
        if (one[0] >= 128 || length is < 3 or > 131072) throw new InvalidDataException();
        var data = new byte[length];
        await stream.ReadExactlyAsync(data, token).ConfigureAwait(false);
        using var reader = new BinaryReader(new MemoryStream(data));
        if (reader.ReadByte() != 0 || reader.Read7BitEncodedInt() != length - reader.BaseStream.Position)
            throw new InvalidDataException();
        using var json = JsonDocument.Parse(data.AsMemory((int)reader.BaseStream.Position));
        if (!json.RootElement.TryGetProperty("players", out var players)) return (null, null);
        return (players.GetProperty("online").GetInt32(), players.GetProperty("max").GetInt32());
    }
}
