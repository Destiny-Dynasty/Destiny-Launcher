using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text.Json;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

internal static class LauncherFeaturesAudit
{
    internal static async Task Run(string root, List<string> checks)
    {
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            checks.Add(message);
        }

        var paths = new LauncherPaths(Path.Combine(root, "recorded-sessions"));
        var sessions = new LocalSessions(paths);
        var player = new LauncherConfig { PlayerName = "Tester" };
        var first = sessions.Begin(player, "Destiny");
        first.GameStarted();
        await Task.Delay(1100);
        first.GameClock!.Stop();
        sessions.Finish(first, "Completado", 0);
        sessions.Finish(first, "Completado", 0);
        var second = sessions.Begin(player, "Destiny Lite");
        sessions.Finish(second, "Cancelado", null);
        var summary = new LocalSessions(paths).Read(player);
        Check(summary.Played == 1 && summary.Seconds >= 1 && summary.History.Length == 2
            && summary.History[0].Result == "Cancelado" && summary.History[1].ExitCode == 0,
            "Local statistics persist play time once and retain failed or cancelled starts");
        Check(sessions.Read(new LauncherConfig { PlayerName = "OtherPlayer" }).History.Length == 0,
            "Session history is separated by local profile");

        var progress = new LaunchDownloadInfo();
        progress.Update("Descargando mapa · 0/20971520 bytes", 0);
        var label = progress.Update("Descargando mapa · 10485760/20971520 bytes", 2);
        Check(label.Contains("MB/s") && label.Contains("~2 s")
            && progress.Steps.Select(step => step.Status).SequenceEqual(new[] { "Completado", "Descargando", "Pendiente" })
            && progress.Steps.Single(step => step.Active).Title == "Paquetes del mapa", "Download ETA and the highlighted step reflect the active transfer");
        progress.Update("No se pudo actualizar el mapa del mundo");
        progress.Update("Preparando Minecraft");
        Check(progress.Steps[1] is { Status: "Sin actualizar", Active: false } && progress.Steps[2].Active,
            "Optional map failure is shown separately from the active Minecraft step");
        Check(LauncherLinks.Parse("destiny-launcher://sesiones") == LauncherSection.Sessions
            && LauncherLinks.Parse("destiny-launcher://ajustes?run=anything") is null
            && LauncherLinks.Parse("destiny-launcher://jugar") is null, "External URLs can navigate only to known, non-executing sections");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var forwarded = new TaskCompletionSource<LauncherSection>();
        var pipeName = LauncherLinks.Channel(paths.Root);
        var listener = LauncherLinks.ListenAsync(pipeName, section => forwarded.TrySetResult(section), stop.Token);
        Check(await LauncherLinks.ForwardAsync(pipeName, LauncherSection.Settings)
            && await forwarded.Task.WaitAsync(stop.Token) == LauncherSection.Settings, "Existing launcher receives the selected section over local IPC");
        stop.Cancel();
        await listener;

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        if (OperatingSystem.IsLinux())
        {
            var runtime = Directory.CreateTempSubdirectory("destiny-rpc-");
            var previous = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            try
            {
                Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", runtime.FullName);
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Bind(new UnixDomainSocketEndPoint(Path.Combine(runtime.FullName, "discord-ipc-0")));
                socket.Listen(1);
                using var linuxPresence = new DiscordPresence();
                linuxPresence.Set(true, "Preparando el modpack");
                await using var connection = new NetworkStream(await socket.AcceptAsync(limit.Token), ownsSocket: true);
                await CheckPresence(linuxPresence, connection, Check, limit.Token);
            }
            finally
            {
                Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", previous);
                var socketPath = Path.Combine(runtime.FullName, "discord-ipc-0");
                File.Delete(socketPath);
                runtime.Delete();
            }
            return;
        }

        var name = "destiny-discord-smoke-" + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var presence = new DiscordPresence(async token =>
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await pipe.ConnectAsync(token); return pipe; }
            catch { pipe.Dispose(); throw; }
        });
        presence.Set(true, "Preparando el modpack");
        await server.WaitForConnectionAsync(limit.Token);
        await CheckPresence(presence, server, Check, limit.Token);
    }

    private static async Task CheckPresence(DiscordPresence presence, Stream server, Action<bool, string> Check, CancellationToken token)
    {
        using var handshake = await Frame(server, 0, token);
        var ready = """{"cmd":"DISPATCH","evt":"READY"}"""u8.ToArray();
        var reply = new byte[ready.Length + 8];
        BinaryPrimitives.WriteInt32LittleEndian(reply, 1);
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(4), ready.Length);
        ready.CopyTo(reply, 8);
        await server.WriteAsync(reply, token);
        using var prepared = await Frame(server, 1, token);
        var preparing = prepared.RootElement.GetProperty("args").GetProperty("activity");
        Check(handshake.RootElement.GetProperty("client_id").GetString() == DiscordPresence.ApplicationId
            && preparing.GetProperty("details").GetString() == "Preparando el modpack"
            && preparing.GetProperty("buttons").GetArrayLength() == 2
            && preparing.GetProperty("timestamps").GetProperty("start").GetInt64() > 0, "Discord RPC sends a timed activity and community buttons");
        presence.Set(true, "Jugando en Destiny");
        using var playing = await Frame(server, 1, token);
        Check(playing.RootElement.GetProperty("args").GetProperty("activity").GetProperty("details").GetString() == "Jugando en Destiny", "Discord RPC follows the game activity");
        presence.Set(false, "");
        using var cleared = await Frame(server, 1, token);
        Check(cleared.RootElement.GetProperty("args").GetProperty("activity").ValueKind == JsonValueKind.Null, "Disabling presence clears the existing Discord status");
    }

    private static async Task<JsonDocument> Frame(Stream stream, int expectedOpcode, CancellationToken token)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, token);
        if (BinaryPrimitives.ReadInt32LittleEndian(header) != expectedOpcode) throw new InvalidDataException("Unexpected Discord opcode.");
        var body = new byte[BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4))];
        await stream.ReadExactlyAsync(body, token);
        return JsonDocument.Parse(body);
    }
}
