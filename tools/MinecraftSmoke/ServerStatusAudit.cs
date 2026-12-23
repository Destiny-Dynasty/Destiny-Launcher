using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DestinyLauncher.Services;

internal static class ServerStatusAudit
{
    public static async Task CheckAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var token = timeout.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, token);
        using var peer = await listener.AcceptTcpClientAsync(token);
        var stream = peer.GetStream();
        var server = new ServerSettings(1, "play.example.org", 25565, true, false);
        var response = DestinyServer.ReadStatusAsync(client.GetStream(), server, token);
        var length = new byte[1];
        await stream.ReadExactlyAsync(length, token);
        byte[] handshake = new byte[length[0] + 2];
        await stream.ReadExactlyAsync(handshake, token);
        if (handshake[0] != 0 || !Encoding.ASCII.GetString(handshake).Contains(server.Address) ||
            !handshake.AsSpan().EndsWith(new byte[] { 0x63, 0xdd, 1, 1, 0 }))
            throw new Exception("Expected a Java status handshake without a login request.");
        var json = """{"players":{"online":32,"max":100},"description":"Destiny"}"""u8.ToArray();
        await stream.WriteAsync(new byte[] { (byte)(json.Length + 2), 0, (byte)json.Length }, token);
        await stream.WriteAsync(json, token);
        var ping = new byte[10];
        await stream.ReadExactlyAsync(ping, token);
        if (ping[0] != 9 || ping[1] != 1) throw new Exception("Invalid status ping");
        await stream.WriteAsync(ping, token);
        var status = await response;
        if (!status.Label.StartsWith("Online") || !status.Label.Contains("32/100") || !status.Label.EndsWith(" ms"))
            throw new Exception("Missing player count or round-trip time");
        if (ServerStatus.Offline(server.Address).Label != "Offline") throw new Exception("Expected Offline");
        var maintenance = await DestinyServer.QueryAsync(server with { Maintenance = true }, token);
        if (maintenance.Label != "En mantenimiento") throw new Exception("Expected maintenance");
        Console.WriteLine($"PASS: Java status handshake, pong and maintenance ({status.Label})");
    }
}
