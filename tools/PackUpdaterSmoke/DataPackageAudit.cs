using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

/// <summary>
/// The world map data packages (<see cref="DataPackageService"/>), against a fake channel and fake release assets served
/// in memory: install, no-op recheck with ETag, incremental update, cleanup, bad downloads, retries, offline, hostile
/// indexes, a locked lot, the per-edition setting and the manifest field.
/// </summary>
internal static class DataPackageAudit
{
    private const string Repository = "Destiny-Dynasty/Destiny-Assets";

    internal static async Task Run(string root)
    {
        Directory.CreateDirectory(root);
        var paths = new LauncherPaths(Path.Combine(root, Guid.NewGuid().ToString("N"))); paths.Ensure();
        var handler = new AssetsHandler();
        var service = new DataPackageService(paths, new AppLogger(paths), new HttpClient(handler), _ => TimeSpan.Zero);
        var instance = paths.GameDirectory;
        var reference = new DataPackageReference { Id = "map-voiomu", Repository = Repository, Channel = "map-voiomu" };
        var packages = new[] { reference };
        var directory = DataPackageService.PackageDirectory(instance, reference.Id);
        var index = Path.Combine(directory, DataPackageService.IndexFileName);
        var checks = new List<string>();
        void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); checks.Add(name); }
        async Task Reject<T>(Func<Task> action, string name) where T : Exception
        {
            try { await action(); }
            catch (T) { checks.Add(name); return; }
            throw new Exception("Expected " + typeof(T).Name + ": " + name);
        }
        string Read(string name) => File.ReadAllText(Path.Combine(directory, name));
        bool NoParts() => !Directory.EnumerateFiles(directory, "*.part").Any();
        var token = CancellationToken.None;

        // 1. First install: every lot, verified; the index is the channel byte for byte.
        handler.Publish("v1", ("lote-0-0.zip", "a1"), ("lote-0-1.zip", "b1"), ("lote-1-0.zip", "c1"));
        var progress = new List<string>();
        var first = await service.SyncAsync(packages, new Recorder(progress), token);
        Check(first.Updated.Single().Version == "v1" && Read("lote-0-0.zip") == "a1" && Read("lote-1-0.zip") == "c1", "Initial install downloads every lot");
        Check(File.ReadAllBytes(index).SequenceEqual(handler.Channel), "indice.json is the channel byte for byte");
        Check(NoParts() && handler.LotRequests == 3, "No .part files are left and each lot is requested once");
        Check(progress.Any(p => p.StartsWith("Descargando mapa · ", StringComparison.Ordinal) && p.EndsWith(" bytes", StringComparison.Ordinal)),
            "Progress is reported as «Descargando mapa · N/M bytes»");
        Check(LauncherPresentation.ProgressStatus("Descargando mapa · 1048576/3145728 bytes") == "Descargando mapa · 1 MB de 3 MB",
            "The progress bar turns map bytes into MB");

        // 2. Same channel: 304 with the cached ETag, nothing downloaded or rewritten.
        handler.LotRequests = 0;
        await service.SyncAsync(packages, null, token);
        Check(handler.LastIfNoneMatch == "\"v1-1\"" && handler.NotModified == 1 && handler.LotRequests == 0, "An unchanged channel answers 304 and downloads nothing");
        Check(Read("lote-0-1.zip") == "b1" && File.ReadAllBytes(index).SequenceEqual(handler.Channel), "A no-op keeps the lots and the index");

        // 3. Incremental update: a changed lot (same name, new hash and release), a new lot with negative coordinates and a
        // removed one. Foreign files and the player's own files stay; stale .part files go.
        File.WriteAllText(Path.Combine(directory, "notas.txt"), "not ours");
        File.WriteAllText(Path.Combine(directory, "lote-9-9.zip.part"), "left from a cut");
        handler.LotRequests = 0;
        handler.Publish("v2", ("lote-0-0.zip", "a2"), ("lote-0-1.zip", "b1"), ("lote--3-12.zip", "d2"));
        await service.SyncAsync(packages, null, token);
        Check(Read("lote-0-0.zip") == "a2" && Read("lote--3-12.zip") == "d2" && handler.LotRequests == 2, "Only changed and new lots are downloaded");
        Check(!File.Exists(Path.Combine(directory, "lote-1-0.zip")), "A lot that left the index is deleted");
        Check(File.Exists(Path.Combine(directory, "notas.txt")) && NoParts(), "Non-lot files are kept and stale .part files are removed");
        Check(File.ReadAllBytes(index).SequenceEqual(handler.Channel), "The index follows the new channel");

        // 4. A corrupt lot: three attempts, then the update fails without touching what is installed.
        var before = File.ReadAllBytes(index);
        handler.LotRequests = 0;
        handler.Publish("v3", ("lote-0-0.zip", "a3"), ("lote-0-1.zip", "b1"), ("lote--3-12.zip", "d2"));
        handler.Corrupt = "lote-0-0.zip";
        await Reject<InvalidDataException>(() => service.SyncAsync(packages, null, token), "A corrupt lot fails the map update");
        Check(handler.LotRequests == 3 && Read("lote-0-0.zip") == "a2" && File.ReadAllBytes(index).SequenceEqual(before) && NoParts(),
            "After three attempts the old lot and the old index stay, with no .part left");
        handler.Corrupt = null;

        // 5. A transient error is retried.
        handler.LotRequests = 0;
        handler.FailOnce = "lote-0-0.zip";
        await service.SyncAsync(packages, null, token);
        Check(handler.LotRequests == 2 && Read("lote-0-0.zip") == "a3", "A transient error is retried and the lot is installed");

        // 6. Offline: the installed copy stays and the package is reported as skipped.
        handler.Offline = true;
        var offline = await service.SyncAsync(packages, null, token);
        Check(offline.Skipped.SequenceEqual(["map-voiomu"]) && Read("lote-0-0.zip") == "a3", "Offline keeps what is installed");
        handler.Offline = false;

        // 7. Hostile or broken indexes are rejected before any download.
        before = File.ReadAllBytes(index);
        foreach (var (label, mutate) in new (string, Action<Dictionary<string, object?>, Dictionary<string, object?>>)[]
        {
            ("another host", (_, lot) => lot["url"] = "https://evil.example/Destiny-Dynasty/Destiny-Assets/releases/download/v4/lote-0-0.zip"),
            ("another repository", (_, lot) => lot["url"] = "https://github.com/someone/else/releases/download/v4/lote-0-0.zip"),
            ("a query string", (_, lot) => lot["url"] = (string)lot["url"]! + "?x=1"),
            ("plain http", (_, lot) => lot["url"] = ((string)lot["url"]!).Replace("https://", "http://")),
            ("a path in the name", (_, lot) => lot["name"] = "../fuera.zip"),
            ("a name that is not a zip", (_, lot) => lot["name"] = "lote-0-0.jar"),
            ("a bad hash", (_, lot) => lot["sha256"] = "1234"),
            ("an empty lot", (_, lot) => lot["size"] = 0),
            ("another package id", (rootJson, _) => rootJson["id"] = "map-otro"),
            ("a newer schema", (rootJson, _) => rootJson["schemaVersion"] = 2),
        })
        {
            handler.LotRequests = 0;
            handler.Publish("v4", mutate, ("lote-0-0.zip", "a4"));
            await Reject<InvalidDataException>(() => service.SyncAsync(packages, null, token), "Rejects an index with " + label);
            Check(handler.LotRequests == 0 && File.ReadAllBytes(index).SequenceEqual(before), "Nothing changes for an index with " + label);
        }
        await Reject<InvalidDataException>(() => service.SyncAsync(
            [new DataPackageReference { Id = "../fuera", Repository = Repository, Channel = "map-voiomu" }], null, token), "Rejects a package id that leaves mappack");

        // 8. A lot that the game holds open without sharing delete cannot be replaced: the update fails, nothing moves, and the
        // next run (with the file free) finishes it.
        handler.Publish("v5", ("lote-0-0.zip", "a5"), ("lote-0-1.zip", "b5"), ("lote--3-12.zip", "d2"));
        before = File.ReadAllBytes(index);
        // Share modes only lock files on Windows; on Linux an open file can always be renamed or replaced.
        if (OperatingSystem.IsWindows())
        {
            using (new FileStream(Path.Combine(directory, "lote-0-0.zip"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                // Windows answers «access denied» (UnauthorizedAccessException) or a sharing violation (IOException).
                try { await service.SyncAsync(packages, null, token); throw new Exception("Expected a locked lot to fail the update"); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { checks.Add("A locked lot fails the update"); }
            }
            Check(File.ReadAllBytes(index).SequenceEqual(before) && Read("lote-0-0.zip") == "a3", "With a locked lot the old index and lot stay");
        }
        await service.SyncAsync(packages, null, token);
        Check(Read("lote-0-0.zip") == "a5" && Read("lote-0-1.zip") == "b5" && NoParts(), "The next run completes the update");
        // Opened the way the game will open it (sharing read and delete), a lot can be replaced while it is open.
        handler.Publish("v6", ("lote-0-0.zip", "a6"), ("lote-0-1.zip", "b5"), ("lote--3-12.zip", "d2"));
        using (new FileStream(Path.Combine(directory, "lote-0-0.zip"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            await service.SyncAsync(packages, null, token);
        Check(Read("lote-0-0.zip") == "a6", "A lot opened with FileShare.Read | Delete is replaced");

        // 8b. Never while a Minecraft holds the shared game directory: nothing is touched.
        handler.Publish("v7", ("lote-0-0.zip", "a7"), ("lote-0-1.zip", "b5"), ("lote--3-12.zip", "d2"));
        before = File.ReadAllBytes(index);
        using (SharedGameDirectoryLock.Acquire(paths, "busy"))
            await Reject<InvalidOperationException>(() => service.SyncAsync(packages, null, token), "A running game on the shared directory stops the map update");
        Check(File.ReadAllBytes(index).SequenceEqual(before) && Read("lote-0-0.zip") == "a6", "With the game running nothing changes");
        await service.SyncAsync(packages, null, token);
        Check(Read("lote-0-0.zip") == "a7", "After the game closes the update goes through");

        // 9. A lot already on disk that the installed index does not know (a cut run) is hashed instead of downloaded.
        File.Delete(index);
        handler.LotRequests = 0;
        await service.SyncAsync(packages, null, token);
        Check(handler.LotRequests == 0 && File.Exists(index), "Verified lots on disk are reused without an index");

        // 10. The per-edition setting and the manifest field.
        var config = new LauncherConfig();
        Check(config.DownloadsMap(PackEdition.Destiny) && config.DownloadsMap(PackEdition.DestinyStaff) && !config.DownloadsMap(PackEdition.DestinyLite),
            "The map is on by default in Destiny and Staff and off in Lite");
        config.DownloadMapPackages[PackEdition.DestinyLite] = true;
        config.DownloadMapPackages[PackEdition.Destiny] = false;
        var saved = JsonSerializer.Deserialize<LauncherConfig>(JsonSerializer.Serialize(config))!;
        Check(saved.DownloadsMap(PackEdition.DestinyLite) && !saved.DownloadsMap(PackEdition.Destiny), "Each edition keeps its own choice in launcher.json");
        var old = JsonSerializer.Deserialize<LauncherConfig>("{\"PlayerName\":\"Old_Player\"}")!;
        Check(old.DownloadsMap(PackEdition.Destiny) && !old.DownloadsMap(PackEdition.DestinyLite), "An old launcher.json without the field uses the defaults");
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var manifest = JsonSerializer.Deserialize<PackManifest>("""{"schemaVersion":2,"packId":"destiny","version":"1","files":[],"dataPackages":[{"id":"map-voiomu","repository":"Destiny-Dynasty/Destiny-Assets","channel":"map-voiomu"}]}""", json)!;
        Check(manifest.SchemaVersion == 2 && manifest.DataPackages?.Single().Channel == "map-voiomu", "The manifest reads dataPackages without a new schema");
        Check(JsonSerializer.Deserialize<PackManifest>("""{"schemaVersion":2,"packId":"destiny","version":"1","files":[]}""", json)!.DataPackages is null,
            "A manifest without dataPackages has none");

        File.WriteAllText(Path.Combine(root, "data-packages-result.json"), JsonSerializer.Serialize(new { checks }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"PASS: data packages ({checks.Count} checks): install, ETag no-op, incremental update, cleanup, corrupt lot, retry, offline, hostile indexes, locked lot, reuse, settings and manifest field.");
    }

    private sealed class Recorder(List<string> sink) : IProgress<(string status, double value)>
    {
        public void Report((string status, double value) value) => sink.Add(value.status);
    }

    /// <summary>raw.githubusercontent.com (the channel, with ETag) and github.com release assets, in memory.</summary>
    private sealed class AssetsHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _assets = new(StringComparer.Ordinal);
        private string _etag = "";
        private int _publishes;
        public byte[] Channel { get; private set; } = [];
        public int LotRequests { get; set; }
        public int NotModified { get; private set; }
        public string? LastIfNoneMatch { get; private set; }
        public string? Corrupt { get; set; }
        public string? FailOnce { get; set; }
        public bool Offline { get; set; }

        public void Publish(string version, params (string name, string content)[] lots) => Publish(version, null, lots);

        public void Publish(string version, Action<Dictionary<string, object?>, Dictionary<string, object?>>? mutate, params (string name, string content)[] lots)
        {
            var entries = new List<Dictionary<string, object?>>();
            foreach (var (name, content) in lots)
            {
                var bytes = Encoding.UTF8.GetBytes(content);
                // A lot keeps the release where its content was first published: unchanged lots keep their URL.
                var tag = "map-voiomu-" + content;
                var url = $"https://github.com/{Repository}/releases/download/{tag}/{name}";
                _assets[url] = bytes;
                entries.Add(new() { ["name"] = name, ["size"] = bytes.Length, ["sha256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), ["url"] = url,
                    ["tiles"] = new[] { new[] { 0, 0, 1 } } });
            }
            var rootJson = new Dictionary<string, object?> { ["schemaVersion"] = 1, ["id"] = "map-voiomu", ["kind"] = "map", ["version"] = version,
                ["world"] = "destinydynasty:voiomu", ["lots"] = entries };
            if (mutate is not null) mutate(rootJson, entries[0]);
            Channel = JsonSerializer.SerializeToUtf8Bytes(rootJson);
            // Every publication has its own ETag (as GitHub's would): a 304 never hides a new body.
            _etag = "\"" + version + "-" + ++_publishes + "\"";
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var uri = request.RequestUri!;
            if (uri.Host == "raw.githubusercontent.com")
            {
                if (Offline) throw new HttpRequestException("offline");
                if (uri.AbsolutePath != $"/{Repository}/main/channels/map-voiomu.json" || !uri.Query.StartsWith("?check=", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                LastIfNoneMatch = request.Headers.IfNoneMatch.FirstOrDefault()?.ToString();
                if (LastIfNoneMatch == _etag) { NotModified++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified)); }
                var channel = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Channel) };
                channel.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(_etag);
                return Task.FromResult(channel);
            }
            LotRequests++;
            var key = uri.GetLeftPart(UriPartial.Path);
            if (!_assets.TryGetValue(key, out var bytes)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var name = uri.Segments[^1];
            if (FailOnce == name) { FailOnce = null; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)); }
            if (Corrupt == name) bytes = bytes.Select(b => (byte)(b ^ 1)).ToArray();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }
}
