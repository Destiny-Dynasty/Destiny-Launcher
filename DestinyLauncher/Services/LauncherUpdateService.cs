using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace DestinyLauncher.Services;

internal sealed record LauncherRelease(int Schema, string Version, string Platform, string InstallerUrl, long Size, string Sha256, string[]? Changelog = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool IsBeta => Version.Contains("-beta.", StringComparison.Ordinal);
}

// The assembly's numeric version omits prerelease labels. Keep them when comparing
// signed releases, so 2.1.0-beta.10 follows beta.9 but still precedes 2.1.0.
internal readonly record struct LauncherVersion(Version Number, int? Beta) : IComparable<LauncherVersion>
{
    internal static bool TryParse(string? text, out LauncherVersion result)
    {
        result = default;
        if (text is null || text.Length > 64) return false;
        var parts = text.Split("-beta.", StringSplitOptions.None);
        if (parts.Length > 2 || !Version.TryParse(parts[0], out var number) ||
            number.Build < 0 || number.Revision >= 0 || number.ToString() != parts[0]) return false;
        int? beta = null;
        if (parts.Length == 2)
        {
            if (!int.TryParse(parts[1], out var n) || n < 1 || n.ToString() != parts[1]) return false;
            beta = n;
        }
        result = new(number, beta);
        return true;
    }
    public int CompareTo(LauncherVersion other)
    {
        var order = Number.CompareTo(other.Number);
        if (order != 0) return order;
        if (Beta is null) return other.Beta is null ? 0 : 1;
        return other.Beta is null ? -1 : Beta.Value.CompareTo(other.Beta.Value);
    }
    public override string ToString() => Beta is null ? Number.ToString(3) : $"{Number.ToString(3)}-beta.{Beta}";
    internal static LauncherVersion Installed
    {
        get
        {
            var asm = typeof(LauncherUpdateService).Assembly;
            var info = System.Reflection.CustomAttributeExtensions
                .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(asm)?.InformationalVersion.Split('+')[0];
            return TryParse(info, out var version) ? version : new(new Version(asm.GetName().Version!.ToString(3)), null);
        }
    }
}

internal sealed class LauncherUpdateService : IDisposable
{
    internal const string Repository = "Destiny-Dynasty/Destiny-Launcher";
    private static readonly Uri Latest = new($"https://api.github.com/repos/{Repository}/releases/latest");
    private readonly HttpClient _http;
    private readonly string _publicKey;
    private readonly string _cache;
    private readonly LauncherVersion _current;
    private readonly string _currentExecutable;
    private readonly string _platform;
    internal LauncherVersion CurrentVersion => _current;
    internal static string PublicKey()
    {
        using var stream = typeof(LauncherUpdateService).Assembly.GetManifestResourceStream("DestinyLauncher.Assets.Signing.launcher-update-public.pem")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    internal LauncherUpdateService(LauncherPaths paths) : this(paths, new HttpClient(), PublicKey(),
        LauncherVersion.Installed.Number, Environment.ProcessPath!, currentBeta: LauncherVersion.Installed.Beta) { }
    internal LauncherUpdateService(LauncherPaths paths, HttpClient client, string publicKey, Version current, string executable, string platform = "win-x64", int? currentBeta = null)
    {
        _http = client; _publicKey = publicKey; _current = new LauncherVersion(new Version(current.ToString(3)), currentBeta); _currentExecutable = executable;
        _platform = platform;
        if (platform is not ("win-x64" or "linux-x64" or "linux-arm64")) throw new ArgumentException("Plataforma no admitida.");
        _cache = Path.Combine(paths.Root, "updates");
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("DestinyLauncher/" + current.ToString(3));
    }
    internal async Task<LauncherRelease?> CheckAsync(CancellationToken token, bool includeBetas = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        // Stable installs never request the prerelease feed.
        var url = includeBetas ? new Uri($"https://api.github.com/repos/{Repository}/releases?per_page=20") : Latest;
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await ReadLimitedAsync(response, includeBetas ? 4194304 : 262144, timeout.Token));
        var version = _current;
        JsonElement root = default;
        void Consider(JsonElement item)
        {
            if (item.GetProperty("draft").GetBoolean()) return;
            var name = item.GetProperty("tag_name").GetString();
            if (name is null || !name.StartsWith('v') || !LauncherVersion.TryParse(name[1..], out var candidate)) return;
            if (candidate.Beta.HasValue != item.GetProperty("prerelease").GetBoolean() ||
                (candidate.Beta.HasValue && !includeBetas) || candidate.CompareTo(version) <= 0) return;
            version = candidate;
            root = item;
        }
        if (includeBetas)
        {
            foreach (var item in json.RootElement.EnumerateArray()) Consider(item);
        }
        else Consider(json.RootElement);
        if (root.ValueKind == JsonValueKind.Undefined) return null;
        var tag = "v" + version;
        var assets = root.GetProperty("assets").EnumerateArray().ToArray();
        string Asset(string name) => assets.Single(a => a.GetProperty("name").GetString() == name).GetProperty("browser_download_url").GetString()!;
        var prefix = _platform == "win-x64" ? "launcher-update" : "launcher-update-" + _platform;
        var manifestUrl = Asset(prefix + ".json"); var signatureUrl = Asset(prefix + ".sig");
        ValidateAssetUri(manifestUrl, tag, prefix + ".json"); ValidateAssetUri(signatureUrl, tag, prefix + ".sig");
        var manifest = await GetLimitedAsync(manifestUrl, 16384, timeout.Token);
        var signature = await GetLimitedAsync(signatureUrl, 1024, timeout.Token);
        var release = VerifyManifest(manifest, signature, _publicKey, _platform);
        if (release.Version != version.ToString()) throw new InvalidDataException("La versión publicada no coincide con su firma.");
        ValidateAssetUri(release.InstallerUrl, tag, AssetName(release.Version, _platform));
        return release;
    }
    internal static LauncherRelease VerifyManifest(byte[] manifest, byte[] signature, string publicKey, string platform = "win-x64")
    {
        using var rsa = RSA.Create(); rsa.ImportFromPem(publicKey);
        if (!rsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException("La firma de la actualización no es válida.");
        var release = JsonSerializer.Deserialize<LauncherRelease>(manifest, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Actualización vacía.");
        if (release.Schema != 1 || release.Platform != platform || !LauncherVersion.TryParse(release.Version, out _)
            || release.Size is < 1 or > 536870912 || release.Sha256 is null || !System.Text.RegularExpressions.Regex.IsMatch(release.Sha256, "^[A-Fa-f0-9]{64}$"))
            throw new InvalidDataException("Manifiesto de actualización inválido.");
        if (release.Changelog is { } notes && (notes.Length > 8 || notes.Any(note => string.IsNullOrWhiteSpace(note) || note.Length > 240 || note.Any(char.IsControl))))
            throw new InvalidDataException("Las notas de actualización no son válidas.");
        return release;
    }
    internal async Task<string> DownloadAsync(LauncherRelease release, IProgress<double> progress, CancellationToken token)
    {
        if (!LauncherVersion.TryParse(release.Version, out var requested) || requested.CompareTo(_current) <= 0) throw new InvalidDataException("Se rechazó una versión anterior.");
        var uri = new Uri(release.InstallerUrl);
        if (release.Platform != _platform) throw new InvalidDataException("La actualización no corresponde a esta plataforma.");
        var assetName = AssetName(release.Version, _platform);
        ValidateAssetUri(uri.AbsoluteUri, "v" + release.Version, assetName);
        InstallationDataService.RejectLinks(_cache);
        Directory.CreateDirectory(_cache);
        var final = Path.Combine(_cache, assetName);
        var temporary = final + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != release.Size) throw new InvalidDataException("El tamaño de la actualización no coincide.");
            await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token))
            await using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[64 * 1024]; long total = 0; int read;
                var lastProgress = Environment.TickCount64;
                while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    total += read;
                    if (total > release.Size) throw new InvalidDataException("La descarga supera el tamaño firmado.");
                    hash.AppendData(buffer, 0, read); await target.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                    if (total == release.Size || Environment.TickCount64 - lastProgress >= 120)
                    {
                        progress.Report((double)total / release.Size);
                        lastProgress = Environment.TickCount64;
                    }
                }
                if (total != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("La actualización está incompleta o fue modificada.");
            }
            // Once the installed launcher has a trusted Windows signature, upgrades
            // must preserve its publisher as well as the mandatory release-key signature.
            var currentPublisher = OperatingSystem.IsWindows() && _platform == "win-x64" ? Authenticode.CertificateSubject(_currentExecutable) : null;
            if (currentPublisher is not null && (Authenticode.TrustedPublisher(_currentExecutable) != currentPublisher
                || Authenticode.TrustedPublisher(temporary) != currentPublisher))
                throw new InvalidDataException("El editor de la actualización no coincide con el launcher instalado.");
            token.ThrowIfCancellationRequested();
            InstallationDataService.RejectLinks(final); File.Move(temporary, final, true);
            return final;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static string AssetName(string version, string platform) => platform switch
    {
        "win-x64" => "DestinyLauncherSetup.exe",
        "linux-x64" => $"destiny-launcher_{version}_amd64.deb",
        "linux-arm64" => $"destiny-launcher_{version}_arm64.deb",
        _ => throw new InvalidDataException("Plataforma no admitida.")
    };
    internal static ProcessStartInfo InstallCommand(string setup, string installDirectory)
    {
        var start = new ProcessStartInfo(setup) { UseShellExecute = false };
        foreach (var arg in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/UPDATE=1", "/AUTORESTART=1", "/UPDATEPID=" + Environment.ProcessId, "/DIR=" + installDirectory })
            start.ArgumentList.Add(arg);
        return start;
    }
    internal static void ValidateAssetUri(string text, string tag, string asset)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "github.com" || !uri.IsDefaultPort
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || uri.AbsolutePath != $"/{Repository}/releases/download/{tag}/{asset}")
            throw new InvalidDataException("La descarga no pertenece a la release oficial de Destiny Launcher.");
    }
    private async Task<byte[]> GetLimitedAsync(string url, int max, CancellationToken token)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode(); return await ReadLimitedAsync(response, max, token);
    }
    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int max, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > max) throw new InvalidDataException("Respuesta demasiado grande.");
        await using var source = await response.Content.ReadAsStreamAsync(token); using var target = new MemoryStream();
        var buffer = new byte[8192]; int read;
        while ((read = await source.ReadAsync(buffer, token)) > 0)
        { if (target.Length + read > max) throw new InvalidDataException("Respuesta demasiado grande."); target.Write(buffer, 0, read); }
        return target.ToArray();
    }
    public void Dispose() => _http.Dispose();
}

internal static class Authenticode
{
    internal static string? CertificateSubject(string file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            // The loader API does not extract certificates from signed PE files.
#pragma warning disable SYSLIB0057
            using var cert = X509Certificate.CreateFromSignedFile(file);
#pragma warning restore SYSLIB0057
            return cert.Subject;
        }
        catch (CryptographicException) { return null; }
    }
    internal static string? TrustedPublisher(string file)
    {
        if (!File.Exists(file)) return null;
        var fileInfo = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = file };
        var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pointer, false);
            var trust = new TrustData { Size = (uint)Marshal.SizeOf<TrustData>(), Ui = 2, Union = 1, File = pointer,
                StateAction = 0, ProviderFlags = 0x1000 }; // Cache-only chain lookup; never stall launch on certificate network I/O.
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref trust) != 0) return null;
            return CertificateSubject(file);
        }
        catch (CryptographicException) { return null; }
        finally { Marshal.DestroyStructure<TrustFile>(pointer); Marshal.FreeHGlobal(pointer); }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct TrustFile { public uint Size; [MarshalAs(UnmanagedType.LPWStr)] public string Path; public IntPtr Handle; public IntPtr Subject; }
    [StructLayout(LayoutKind.Sequential)] private struct TrustData
    { public uint Size; public IntPtr Policy; public IntPtr Sip; public uint Ui; public uint Revocation; public uint Union; public IntPtr File; public uint StateAction; public IntPtr State; public IntPtr Url; public uint ProviderFlags; public uint Context; public IntPtr Settings; }
    [DllImport("wintrust.dll", ExactSpelling = true)] private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
}
