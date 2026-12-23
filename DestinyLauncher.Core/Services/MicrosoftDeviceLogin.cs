using System.Text.Json;
using CmlLib.Core.Auth.Microsoft;
using XboxAuthNet.OAuth;

namespace DestinyLauncher.Services;

internal static class MicrosoftDeviceLogin
{
    internal const string VerificationUrl = "https://www.microsoft.com/link";

    internal static async Task<MicrosoftOAuthResponse> RequestAsync(HttpClient client, Action<string> showCode, CancellationToken token)
    {
        var app = JELoginHandler.DefaultMicrosoftOAuthClientInfo;
        using var request = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = app.ClientId, ["scope"] = app.Scopes, ["response_type"] = "device_code"
        });
        using var start = await client.PostAsync("https://login.live.com/oauth20_connect.srf", request, token);
        start.EnsureSuccessStatusCode();
        using var payload = JsonDocument.Parse(await start.Content.ReadAsStringAsync(token));
        var data = payload.RootElement;
        var userCode = data.GetProperty("user_code").GetString();
        var deviceCode = data.GetProperty("device_code").GetString();
        if (data.GetProperty("verification_uri").GetString() != VerificationUrl
            || string.IsNullOrWhiteSpace(userCode) || string.IsNullOrWhiteSpace(deviceCode))
            throw new InvalidDataException("Respuesta de Microsoft no válida.");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(data.GetProperty("expires_in").GetInt32()));
        var interval = Math.Max(1, data.GetProperty("interval").GetInt32());
        deadline.Token.ThrowIfCancellationRequested();
        showCode(userCode);
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(interval), deadline.Token);
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = app.ClientId, ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["device_code"] = deviceCode
            });
            using var response = await client.PostAsync("https://login.live.com/oauth20_token.srf", form, deadline.Token);
            var body = await response.Content.ReadAsStringAsync(deadline.Token);
            using var result = JsonDocument.Parse(body);
            if (result.RootElement.TryGetProperty("error", out var error))
            {
                switch (error.GetString())
                {
                    case "authorization_pending": continue;
                    case "slow_down": interval += 5; continue;
                    case "authorization_declined" or "access_denied" or "expired_token": throw new OperationCanceledException();
                    default: throw new InvalidDataException("Microsoft no autorizó la solicitud.");
                }
            }
            response.EnsureSuccessStatusCode();
            return MicrosoftOAuthResponse.FromHttpResponse(body, (int)response.StatusCode, response.ReasonPhrase ?? "");
        }
    }
}
