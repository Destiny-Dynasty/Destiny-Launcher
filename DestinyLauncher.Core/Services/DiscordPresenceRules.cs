using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DestinyLauncher.Services;

internal sealed partial record DiscordPresenceRules(
    int SchemaVersion, string Launcher, string Preparing, string Menu, string Game, string DestinyDimension,
    Dictionary<string, string> Dimensions, Dictionary<string, string> Namespaces, DiscordPresenceRules.Zone[] Zones)
{
    internal static readonly Uri FeedUri = new("https://raw.githubusercontent.com/Destiny-Dynasty/Destiny-Launcher/presence-config/rich-presence.json");
    private const int MaxFeedBytes = 128 * 1024;
    private const int MaxTextLength = 128;
    private static readonly HttpClient FeedClient = new(new HttpClientHandler { AllowAutoRedirect = false });
    private static readonly Lazy<DiscordPresenceRules> Bundled = new(() =>
    {
        using var stream = typeof(DiscordPresenceRules).Assembly.GetManifestResourceStream("DestinyLauncher.RichPresence.json")
            ?? throw new InvalidOperationException("No se encontró la configuración incluida de Rich Presence.");
        return Validate(JsonSerializer.Deserialize<DiscordPresenceRules>(stream, JsonSerializerOptions.Web))
            ?? throw new InvalidOperationException("La configuración incluida de Rich Presence es inválida.");
    });

    internal sealed record Zone(string Dimension, string Text, int? MinX, int? MaxX, int? MinZ, int? MaxZ, int? MinY, int? MaxY)
    {
        internal bool Contains(string dimension, int x, int y, int z) => Dimension == dimension
            && x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ
            && (MinY is null || y >= MinY) && (MaxY is null || y <= MaxY);
    }

    [GeneratedRegex(@"\A[a-z0-9_.-]+:[a-z0-9_/.-]+\z", RegexOptions.CultureInvariant)]
    internal static partial Regex RegistryKey();

    [GeneratedRegex(@"\A[a-z0-9_.-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamespaceKey();

    internal string ForPosition(string dimension, int x, int y, int z)
    {
        var zone = Zones.FirstOrDefault(zone => zone.Contains(dimension, x, y, z));
        if (zone is not null) return zone.Text;
        if (Dimensions.TryGetValue(dimension, out var exact)) return exact;
        var name = dimension[..dimension.IndexOf(':')];
        if (Namespaces.TryGetValue(name, out var text)) return text;
        if (name != "destinydynasty" || dimension.Contains('/')) return Game;
        var world = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(dimension[(name.Length + 1)..].Replace('_', ' '));
        var detail = DestinyDimension.Replace("{world}", world, StringComparison.Ordinal);
        return IsText(detail) ? detail : Game;
    }

    internal static DiscordPresenceRules ReadCached(LauncherPaths paths)
    {
        var cache = CacheFile(paths);
        try
        {
            InstallationDataService.RejectLinks(cache);
            if (!File.Exists(cache)) return Bundled.Value;
            using var stream = File.OpenRead(cache);
            if (stream.Length > MaxFeedBytes) return Bundled.Value;
            return Validate(JsonSerializer.Deserialize<DiscordPresenceRules>(stream, JsonSerializerOptions.Web)) ?? Bundled.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return Bundled.Value; }
    }

    internal static async Task<DiscordPresenceRules> RefreshAsync(LauncherPaths paths, DiscordPresenceRules fallback,
        CancellationToken token, HttpClient? client = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(FeedUri + $"?check={Guid.NewGuid():N}"));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        try
        {
            using var response = await (client ?? FeedClient).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxFeedBytes) return fallback;
            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var bytes = new byte[MaxFeedBytes + 1];
            var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, timeout.Token).ConfigureAwait(false);
            if (count > MaxFeedBytes) return fallback;
            var payload = bytes.AsMemory(0, count);
            var rules = Validate(JsonSerializer.Deserialize<DiscordPresenceRules>(payload.Span, JsonSerializerOptions.Web));
            if (rules is null) return fallback;
            await TryCacheAsync(paths, payload, timeout.Token).ConfigureAwait(false);
            return rules;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException) { return fallback; }
    }

    private static async Task TryCacheAsync(LauncherPaths paths, ReadOnlyMemory<byte> payload, CancellationToken token)
    {
        var cache = CacheFile(paths);
        var temporary = $"{cache}.{Guid.NewGuid():N}.tmp";
        try
        {
            InstallationDataService.RejectLinks(cache);
            Directory.CreateDirectory(paths.Cache);
            await File.WriteAllBytesAsync(temporary, payload, token).ConfigureAwait(false);
            File.Move(temporary, cache, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException) { }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string CacheFile(LauncherPaths paths) => Path.Combine(paths.Cache, "rich-presence.json");

    private static DiscordPresenceRules? Validate(DiscordPresenceRules? rules)
    {
        if (rules is not { SchemaVersion: 1, Dimensions: not null, Namespaces: not null, Zones: { Length: <= 512 } }
            || !IsText(rules.Launcher) || !IsText(rules.Preparing) || !IsText(rules.Menu) || !IsText(rules.Game) || !IsText(rules.DestinyDimension)
            || rules.Dimensions.Any(entry => !RegistryKey().IsMatch(entry.Key) || !IsText(entry.Value))
            || rules.Namespaces.Any(entry => !NamespaceKey().IsMatch(entry.Key) || !IsText(entry.Value))
            || rules.Zones.Any(zone => zone is null || zone.Dimension is not { Length: > 0 and <= 128 } || !RegistryKey().IsMatch(zone.Dimension)
                || !IsText(zone.Text) || zone.MinX is null || zone.MaxX is null || zone.MinZ is null || zone.MaxZ is null
                || zone.MinX > zone.MaxX || zone.MinZ > zone.MaxZ || (zone.MinY is not null && zone.MaxY is not null && zone.MinY > zone.MaxY))) return null;
        return rules;
    }

    private static bool IsText(string? value) => value is { Length: > 0 and <= MaxTextLength }
        && !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);
}
