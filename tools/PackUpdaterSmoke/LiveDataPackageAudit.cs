using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

/// <summary>
/// The real world map package: <see cref="DataPackageService"/> against the published channel
/// (raw.githubusercontent.com/Destiny-Dynasty/Destiny-Assets/main/channels/map-voiomu.json) and its real release assets, in an isolated
/// temporary game directory. To keep it small, the channel index is trimmed on its way in to the N smallest lots (or "all"); every
/// other byte goes to the network untouched. Checks size, SHA-256 (recomputed here independently), that each lot is a readable zip
/// (never extracted or executed) and that a second run downloads nothing.
/// Usage: PackUpdaterSmoke --live-data-packages &lt;root&gt; [lots|all]
/// </summary>
internal static class LiveDataPackageAudit
{
    private const string Repository = "Destiny-Dynasty/Destiny-Assets";
    private const string Channel = "map-voiomu";

    internal static async Task Run(string root, string? count)
    {
        var lots = count is null ? 2 : count == "all" ? int.MaxValue : int.Parse(count);
        var paths = new LauncherPaths(Path.Combine(Path.GetFullPath(root), Guid.NewGuid().ToString("N"))); paths.Ensure();
        var handler = new TrimmingHandler(lots);
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DestinyLauncher-Test");
        var service = new DataPackageService(paths, new AppLogger(paths), http);
        var reference = new DataPackageReference { Id = "map-voiomu", Repository = Repository, Channel = Channel };
        var checks = new List<string>();
        void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); checks.Add(name); }

        var first = await service.SyncAsync([reference], null, CancellationToken.None);
        var directory = DataPackageService.PackageDirectory(paths.GameDirectory, reference.Id);
        var index = JsonSerializer.Deserialize<DataPackageIndex>(File.ReadAllBytes(Path.Combine(directory, DataPackageService.IndexFileName)),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Check(first.Skipped.Count == 0 && first.Updated.Single().Version == index.Version, "The real channel is read and its package installed");
        Check(index.Lots.Count == Math.Min(lots, handler.PublishedLots) && handler.LotRequests == index.Lots.Count, "Only the chosen lots are downloaded, once each");
        long bytes = 0;
        foreach (var lot in index.Lots)
        {
            var file = Path.Combine(directory, lot.Name);
            await using (var stream = File.OpenRead(file))
            {
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
                Check(stream.Length == lot.Size && hash == lot.Sha256.ToLowerInvariant(), $"{lot.Name}: size and SHA-256 match the published index");
            }
            using (var zip = ZipFile.OpenRead(file)) Check(zip.Entries.Count > 0, $"{lot.Name}: a readable zip with {zip.Entries.Count} entries (not extracted)");
            bytes += lot.Size;
        }
        Check(!Directory.EnumerateFiles(directory, "*.part").Any() && !Directory.EnumerateFiles(directory, "*.old").Any(), "No temporary files are left");
        Check(!directory.Contains(".minecraft", StringComparison.OrdinalIgnoreCase)
            && !directory.StartsWith(new LauncherPaths().Root, StringComparison.OrdinalIgnoreCase), "Everything stays in the temporary test folder");

        handler.LotRequests = 0;
        var second = await service.SyncAsync([reference], null, CancellationToken.None);
        Check(second.Updated.Single().Downloaded == 0 && handler.LotRequests == 0, "A second run downloads nothing (channel " + handler.LastStatus + ")");

        File.WriteAllText(Path.Combine(paths.Root, "live-data-packages.json"), JsonSerializer.Serialize(new
        {
            channel = $"https://raw.githubusercontent.com/{Repository}/main/channels/{Channel}.json", index.Version, publishedLots = handler.PublishedLots,
            publishedBytes = handler.PublishedBytes, downloadedLots = index.Lots.Count, downloadedBytes = bytes, directory, checks
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"PASS: real map package {index.Version}: {index.Lots.Count} of {handler.PublishedLots} lots ({bytes / 1048576d:0.0} of "
            + $"{handler.PublishedBytes / 1048576d:0} MB) downloaded from GitHub and verified; second run is a no-op; {directory}");
    }

    /// <summary>The real network, with the channel index cut to the N smallest lots.</summary>
    private sealed class TrimmingHandler(int lots) : DelegatingHandler(new HttpClientHandler())
    {
        public int LotRequests { get; set; }
        public int PublishedLots { get; private set; }
        public long PublishedBytes { get; private set; }
        public HttpStatusCode LastStatus { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var isChannel = request.RequestUri!.Host == "raw.githubusercontent.com";
            if (!isChannel) LotRequests++;
            var response = await base.SendAsync(request, token);
            if (!isChannel) return response;
            LastStatus = response.StatusCode;
            if (response.StatusCode != HttpStatusCode.OK) return response;
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(token))!.AsObject();
            var all = json["lots"]!.AsArray().Select(l => l!).ToList();
            PublishedLots = all.Count;
            PublishedBytes = all.Sum(l => (long)l["size"]!);
            var keep = all.OrderBy(l => (long)l["size"]!).Take(lots).Select(l => l.DeepClone()).ToArray();
            json["lots"] = new JsonArray(keep);
            var trimmed = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(json)), RequestMessage = request };
            if (response.Headers.ETag is not null) trimmed.Headers.ETag = response.Headers.ETag;
            response.Dispose();
            return trimmed;
        }
    }
}
