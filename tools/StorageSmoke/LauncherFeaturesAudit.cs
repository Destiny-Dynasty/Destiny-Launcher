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

        var rules = await CheckPresenceFeed(paths, Check);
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
                linuxPresence.Set(true, rules.Launcher);
                await using var connection = new NetworkStream(await socket.AcceptAsync(limit.Token), ownsSocket: true);
                await CheckPresence(linuxPresence, connection, rules, Check, limit.Token);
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
        presence.Set(true, rules.Launcher);
        await server.WaitForConnectionAsync(limit.Token);
        await CheckPresence(presence, server, rules, Check, limit.Token);
    }

    private static async Task<DiscordPresenceRules> CheckPresenceFeed(LauncherPaths paths, Action<bool, string> Check)
    {
        var bundled = DiscordPresenceRules.ReadCached(paths);
        Check(bundled.ForPosition("destinydynasty:voiomu", -12082, -64, 13198) == "Explorando Paradei"
            && bundled.ForPosition("destinydynasty:voiomu", 14924, 320, 40053) == "Explorando Paradei"
            && bundled.ForPosition("destinydynasty:voiomu", -14393, -64, -8521) == "Explorando Ryom"
            && bundled.ForPosition("destinydynasty:voiomu", 14393, 320, 12136) == "Explorando Ryom"
            && bundled.ForPosition("destinydynasty:voiomu", 0, 70, 13000) == "Explorando Voiomu",
            "Paradei and Ryom include their X/Z borders at any height and leave the gap as Voiomu");
        Check(bundled.ForPosition("minecells:promenade", 0, 70, 13000) == "Explorando MineCells"
            && bundled.ForPosition("minecells:new/level", 0, 70, 13000) == "Explorando MineCells"
            && bundled.ForPosition("minecraft:the_end", 0, 70, 13000) == "Explorando el End"
            && bundled.ForPosition("minecraft:the_nether", 0, 70, 13000) == "Explorando el Nether"
            && bundled.ForPosition("minecraft:overworld", 0, 70, 13000) == "Explorando la Superficie",
            "MineCells uses a namespace rule and vanilla keeps its dimension-specific texts");
        using var client = new HttpClient(new PresenceFeedHandler(Check,
            JsonSerializer.Serialize(bundled with { Menu = "En el menú alternativo", Preparing = "Cargando Destiny" }, JsonSerializerOptions.Web),
            JsonSerializer.Serialize(bundled with
            {
                Menu = "En el menú actualizado",
                Zones = [bundled.Zones[0] with { Text = "Visitando Paradei", MaxX = 10 }, bundled.Zones[1]]
            }, JsonSerializerOptions.Web),
            """{"schemaVersion":1,"zones":[]}""", null));
        var first = await DiscordPresenceRules.RefreshAsync(paths, bundled, CancellationToken.None, client);
        var next = await DiscordPresenceRules.RefreshAsync(paths, first, CancellationToken.None, client);
        Check(first.Menu == "En el menú alternativo" && first.Preparing == "Cargando Destiny"
            && next.Menu == "En el menú actualizado" && next.ForPosition("destinydynasty:voiomu", 10, 70, 20000) == "Visitando Paradei"
            && next.ForPosition("destinydynasty:voiomu", 11, 70, 20000) == "Explorando Voiomu",
            "Consecutive play refreshes pick up changed phrases and changed coordinates");
        var invalid = await DiscordPresenceRules.RefreshAsync(paths, next, CancellationToken.None, client);
        var offline = await DiscordPresenceRules.RefreshAsync(paths, invalid, CancellationToken.None, client);
        Check(ReferenceEquals(next, invalid) && ReferenceEquals(next, offline)
            && DiscordPresenceRules.ReadCached(paths).Menu == next.Menu,
            "Bad or unavailable remote rules preserve the last validated session and disk cache");
        return next;
    }

    private sealed class PresenceFeedHandler(Action<bool, string> check, params string?[] content) : HttpMessageHandler
    {
        private int _request;
        private string? _lastQuery;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            check(uri.GetLeftPart(UriPartial.Path) == DiscordPresenceRules.FeedUri.AbsoluteUri
                && uri.Query.StartsWith("?check=", StringComparison.Ordinal) && uri.Query != _lastQuery
                && request.Headers.CacheControl?.NoCache == true, "Each presence refresh reads the configured GitHub path with a fresh request");
            _lastQuery = uri.Query;
            var body = content[_request++];
            return body is not null
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) })
                : Task.FromException<HttpResponseMessage>(new HttpRequestException("offline"));
        }
    }

    private static async Task CheckPresence(DiscordPresence presence, Stream server, DiscordPresenceRules rules, Action<bool, string> Check, CancellationToken token)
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
        var buttons = activity.GetProperty("buttons");
        Check(handshake.RootElement.GetProperty("client_id").GetString() == "1281237702100127817"
            && activity.GetProperty("details").GetString() == "En el Launcher"
            && buttons.GetArrayLength() == 2
            && buttons[0].GetProperty("label").GetString() == "Abrir launcher"
            && buttons[0].GetProperty("url").GetString() == "https://destinydynasty.site/abrir-launcher?abrir=1"
            && buttons[1].GetProperty("label").GetString() == "Sitio web"
            && buttons[1].GetProperty("url").GetString() == "https://destinydynasty.site"
            && activity.GetProperty("timestamps").GetProperty("start").GetInt64() > 0, "Discord receives the launcher activity and the two HTTPS buttons");

        var java = new ProcessStartInfo { UseShellExecute = false };
        java.Environment[MinecraftPresenceSignal.EnvironmentKey] = "unused";
        Check(MinecraftPresenceSignal.Attach(java, false) is null
            && !java.Environment.ContainsKey(MinecraftPresenceSignal.EnvironmentKey), "Opting out disables the local coordinate channel");
        using var signal = MinecraftPresenceSignal.Attach(java, true) ?? throw new InvalidOperationException("The game activity channel is unavailable.");
        signal.Observe(rules with
        {
            Zones =
            [
                new("destinydynasty:paradei", "Explorando Cripta", -50, -20, 80, 120, 0, 15),
                new("destinydynasty:paradei", "Explorando Ciudadela", -80, 0, 40, 160, null, null),
                .. rules.Zones
            ]
        }, text => presence.Set(true, text));
        var address = java.Environment[MinecraftPresenceSignal.EnvironmentKey]!.Split(':');
        using var sender = new UdpClient(AddressFamily.InterNetwork);
        sender.Connect(IPAddress.Loopback, int.Parse(address[0], System.Globalization.CultureInfo.InvariantCulture));
        await sender.SendAsync(Encoding.ASCII.GetBytes("00000000000000000000000000000000|destinydynasty:paradei|-50|10|80").AsMemory(), token);
        foreach (var (packet, expected) in new[]
        {
            ("menu", rules.Menu),
            ("destinydynasty:paradei|-50|15|80", "Explorando Cripta"),
            ("destinydynasty:paradei|-50|16|80", "Explorando Ciudadela"),
            ("destinydynasty:paradei|20|64|80", "Explorando Paradei"),
            ("menu", rules.Menu)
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
