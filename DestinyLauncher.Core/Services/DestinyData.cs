namespace DestinyLauncher.Services;

internal static class DestinyData
{
    internal const string Root = "https://data.destinydynasty.site/";
    private static readonly Uri Pages = new(Root);
    private static readonly Uri Repository = new("https://raw.githubusercontent.com/Destiny-Dynasty/Static-Data/main/");

    // Same public files through GitHub's raw endpoint during a DNS, TLS or Pages outage.
    // Keep a single deadline and never rewrite unrelated third-party artwork URLs.
    internal static async Task<HttpResponseMessage> GetAsync(HttpClient client, Uri uri, HttpCompletionOption completion, CancellationToken token)
    {
        if (!Pages.IsBaseOf(uri) || !string.IsNullOrEmpty(uri.UserInfo))
            return await client.GetAsync(uri, completion, token).ConfigureAwait(false);
        try
        {
            var response = await client.GetAsync(uri, completion, token).ConfigureAwait(false);
            if ((int)response.StatusCode < 500) return response;
            response.Dispose();
        }
        catch (HttpRequestException) when (!token.IsCancellationRequested) { }
        var mirror = new Uri(Repository.AbsoluteUri + uri.AbsolutePath.TrimStart('/'));
        return await client.GetAsync(mirror, completion, token).ConfigureAwait(false);
    }
}
