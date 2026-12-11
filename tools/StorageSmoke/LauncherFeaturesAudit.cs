using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text;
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
                linuxPresence.Set(true, DiscordPresence.LauncherActivity);
                await using var connection = new NetworkStream(await socket.AcceptAsync(limit.Token), ownsSocket: true);
                await CheckPresence(linuxPresence, connection, paths, Check, limit.Token);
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
        presence.Set(true, DiscordPresence.LauncherActivity);
        await server.WaitForConnectionAsync(limit.Token);
        await CheckPresence(presence, server, paths, Check, limit.Token);
    }

    private static async Task CheckPresence(DiscordPresence presence, Stream server, LauncherPaths paths, Action<bool, string> Check, CancellationToken token)
    {
        using var handshake = await Frame(server, 0, token);
        var ready = """{"cmd":"DISPATCH","evt":"READY"}"""u8.ToArray();
        var reply = new byte[ready.Length + 8];
        BinaryPrimitives.WriteInt32LittleEndian(reply, 1);
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(4), ready.Length);
        ready.CopyTo(reply, 8);
        await server.WriteAsync(reply, token);
        using var launcher = await Frame(server, 1, token);
        var activity = launcher.RootElement.GetProperty("args").GetProperty("activity");
        Check(handshake.RootElement.GetProperty("client_id").GetString() == "1281237702100127817"
            && activity.GetProperty("details").GetString() == "En el Launcher"
            && activity.GetProperty("buttons").GetArrayLength() == 2
            && activity.GetProperty("timestamps").GetProperty("start").GetInt64() > 0, "The new Discord application receives the launcher activity and community buttons");

        var config = Directory.CreateDirectory(Path.Combine(paths.GameDirectory, "config", "destinydynasty"));
        await File.WriteAllTextAsync(Path.Combine(config.FullName, "launcher-presence-zones.json"), """
            [
              {"dimension":"destinydynasty:paradei","name":"Cripta","minX":-50,"maxX":-20,"minY":0,"maxY":15,"minZ":80,"maxZ":120},
              {"dimension":"destinydynasty:paradei","name":"Ciudadela","minX":-80,"maxX":0,"minZ":40,"maxZ":160}
            ]
            """, token);
        var java = new ProcessStartInfo { UseShellExecute = false };
        java.Environment[MinecraftPresenceSignal.EnvironmentKey] = "unused";
        Check(MinecraftPresenceSignal.Attach(java, paths, false) is null
            && !java.Environment.ContainsKey(MinecraftPresenceSignal.EnvironmentKey), "Opting out disables the local coordinate channel");
        using var signal = MinecraftPresenceSignal.Attach(java, paths, true) ?? throw new InvalidOperationException("The game activity channel is unavailable.");
        signal.Observe(text => presence.Set(true, text));
        var address = java.Environment[MinecraftPresenceSignal.EnvironmentKey]!.Split(':');
        using var sender = new UdpClient(AddressFamily.InterNetwork);
        sender.Connect(IPAddress.Loopback, int.Parse(address[0], System.Globalization.CultureInfo.InvariantCulture));
        await sender.SendAsync(Encoding.ASCII.GetBytes("00000000000000000000000000000000|destinydynasty:paradei|-50|10|80").AsMemory(), token);
        foreach (var (packet, expected) in new[]
        {
            ("menu", "En el menú"),
            ("destinydynasty:paradei|-50|15|80", "Explorando Cripta"),
            ("destinydynasty:paradei|-50|16|80", "Explorando Ciudadela"),
            ("destinydynasty:paradei|20|64|80", "Explorando Paradei"),
            ("menu", "En el menú")
        })
        {
            await sender.SendAsync(Encoding.ASCII.GetBytes(address[1] + "|" + packet).AsMemory(), token);
            using var frame = await Frame(server, 1, token);
            Check(frame.RootElement.GetProperty("args").GetProperty("activity").GetProperty("details").GetString() == expected,
                $"Local game state displays {expected} without sending block coordinates to Discord");
        }
        signal.Stop();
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
