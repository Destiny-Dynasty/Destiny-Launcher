using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;

namespace DestinyLauncher.Services;

internal sealed class DiscordPresence(Func<CancellationToken, Task<Stream>>? transport = null) : IDisposable
{
    // Public application ID used by the desktop Rich Presence connection.
    internal const string ApplicationId = "1281237702100127817";
    private sealed record Activity(string Text, long Start);
    private readonly Channel<Activity?> _updates = Channel.CreateBounded<Activity?>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private Task? _worker;
    private string? _lastText;
    private DiscordPresenceRules? _rules;

    internal DiscordPresenceRules Rules(LauncherPaths paths) => _rules ??= DiscordPresenceRules.ReadCached(paths);

    internal async Task BeginPlayAsync(LauncherPaths paths, bool enabled, CancellationToken token)
    {
        if (!enabled) return;
        Set(true, Rules(paths).Preparing);
        var rules = await DiscordPresenceRules.RefreshAsync(paths, Rules(paths), token);
        if (token.IsCancellationRequested) return;
        _rules = rules;
        Set(true, rules.Preparing);
    }

    internal void Set(bool enabled, string text)
    {
        var current = enabled ? text : null;
        if (_lastText == current) return;
        if (!_updates.Writer.TryWrite(current is null ? null : new Activity(current, DateTimeOffset.UtcNow.ToUnixTimeSeconds()))) return;
        _lastText = current;
        _worker ??= Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        var token = _stop.Token;
        Activity? activity = null;
        try
        {
            while (true)
            {
                while (_updates.Reader.TryRead(out var change)) activity = change;
                if (activity is null)
                {
                    activity = await _updates.Reader.ReadAsync(token);
                    continue;
                }
                try
                {
                    using var connection = await (transport ?? ConnectAsync)(token);
                    using var connectionStop = CancellationTokenSource.CreateLinkedTokenSource(token);
                    var connectionToken = connectionStop.Token;
                    Task<(int Op, byte[] Body)>? read = null;
                    try
                    {
                        await WriteAsync(connection, 0, JsonSerializer.SerializeToUtf8Bytes(new { v = 1, client_id = ApplicationId }), connectionToken);
                        using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(connectionToken))
                        {
                            handshake.CancelAfter(TimeSpan.FromSeconds(3));
                            try
                            {
                                var frame = await ReadAsync(connection, handshake.Token);
                                if (frame.Op != 1) throw new IOException("Discord rejected the IPC handshake.");
                                using var response = JsonDocument.Parse(frame.Body);
                                if (response.RootElement.ValueKind != JsonValueKind.Object ||
                                    !response.RootElement.TryGetProperty("evt", out var evt) || evt.ValueKind != JsonValueKind.String ||
                                    evt.GetString() != "READY")
                                    throw new IOException("Discord did not acknowledge the IPC handshake.");
                            }
                            catch (OperationCanceledException) when (!connectionToken.IsCancellationRequested)
                            {
                                throw new TimeoutException("Discord did not respond to the IPC handshake.");
                            }
                        }
                        await SendAsync(connection, activity, connectionToken);
                        read = ReadAsync(connection, connectionToken);
                        var changed = _updates.Reader.WaitToReadAsync(connectionToken).AsTask();
                        while (activity is not null)
                        {
                            if (await Task.WhenAny(read, changed) == read)
                            {
                                var frame = await read;
                                if (frame.Op == 2) throw new IOException("Discord disconnected.");
                                if (frame.Op == 3) await WriteAsync(connection, 4, frame.Body, connectionToken);
                                read = ReadAsync(connection, connectionToken);
                            }
                            if (!changed.IsCompleted) continue;
                            if (!await changed) return;
                            while (_updates.Reader.TryRead(out var next)) activity = next;
                            await SendAsync(connection, activity, connectionToken);
                            if (activity is not null) changed = _updates.Reader.WaitToReadAsync(connectionToken).AsTask();
                        }
                    }
                    finally
                    {
                        connectionStop.Cancel();
                        if (read is not null)
                            try { await read; } catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
                    }
                }
                catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or UnauthorizedAccessException or JsonException)
                {
                    // No Discord client, or it exited. Retry quietly at a low frequency.
                    using var delay = CancellationTokenSource.CreateLinkedTokenSource(token);
                    delay.CancelAfter(TimeSpan.FromSeconds(30));
                    try { await _updates.Reader.WaitToReadAsync(delay.Token); }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException) { }
    }

    private static byte[] BuildActivityBytes(Activity? activity) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        cmd = "SET_ACTIVITY",
        nonce = Guid.NewGuid().ToString("N"),
        args = new
        {
            pid = Environment.ProcessId,
            activity = activity is null ? null : new
            {
                details = activity.Text,
                timestamps = new { start = activity.Start },
                buttons = new[] {
                    new { label = "Comunidad de Discord", url = "https://dsc.gg/destiny-dynasty-mc" },
                    new { label = "Web de Destiny", url = "https://destinydynasty.site" }
                }
            }
        }
    });

    private static Task SendAsync(Stream stream, Activity? activity, CancellationToken token) =>
        WriteAsync(stream, 1, BuildActivityBytes(activity), token);

    private static async Task WriteAsync(Stream stream, int opcode, byte[] payload, CancellationToken token)
    {
        var packet = new byte[payload.Length + 8];
        BinaryPrimitives.WriteInt32LittleEndian(packet, opcode);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), payload.Length);
        payload.CopyTo(packet, 8);
        await stream.WriteAsync(packet, token);
        await stream.FlushAsync(token);
    }

    private static async Task<(int Op, byte[] Body)> ReadAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, token);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (length is < 0 or > 64 * 1024) throw new IOException("Invalid Discord RPC frame.");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, token);
        return (BinaryPrimitives.ReadInt32LittleEndian(header), payload);
    }

    private static async Task<Stream> ConnectAsync(CancellationToken token)
    {
        if (OperatingSystem.IsWindows())
        {
            for (var i = 0; i < 10; i++)
            {
                var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                try { await pipe.ConnectAsync(35, token); return pipe; }
                catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { pipe.Dispose(); }
                catch { pipe.Dispose(); throw; }
            }
        }
        else
        {
            var roots = new[] { Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), Environment.GetEnvironmentVariable("TMPDIR"), Path.GetTempPath(), "/tmp" };
            foreach (var root in roots.OfType<string>().Where(Path.IsPathFullyQualified).Distinct())
                foreach (var prefix in new[] { root, Path.Combine(root, "app", "com.discordapp.Discord") })
                    for (var i = 0; i < 10; i++)
                    {
                        var path = Path.Combine(prefix, $"discord-ipc-{i}");
                        if (System.Text.Encoding.UTF8.GetByteCount(path) >= 108 || !File.Exists(path)) continue;
                        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                        try { await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), token); return new NetworkStream(socket, true); }
                        catch (SocketException) { socket.Dispose(); }
                        catch { socket.Dispose(); throw; }
                    }
        }
        throw new IOException("Discord desktop IPC unavailable.");
    }

    public void Dispose()
    {
        _updates.Writer.TryComplete();
        _stop.Cancel();
        if (_worker is null) _stop.Dispose();
        else _ = _worker.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }
}
