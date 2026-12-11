using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DestinyLauncher.Models;

internal sealed partial class LaunchDownloadInfo
{
    internal static readonly string[] Stages = ["Mods y configuraciones", "Paquetes del mapa", "Preparación de Minecraft"];
    internal const string MapSkipped = "Mapa omitido";
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private string? _transfer;
    private long _lastBytes;
    private double _lastSample;
    private double _rate;
    private bool _mapSkipped;
    private bool _mapFailed;
    private int _stage;
    private string _state = "Comprobando";

    [GeneratedRegex(@"^(Descargando .+) · (\d+)/(\d+) bytes$")]
    private static partial Regex ByteProgress();

    internal string[] Steps => Stages.Select((_, index) => index == 1 && _mapSkipped ? "Omitido"
        : index == 1 && _mapFailed ? "Sin actualizar"
        : index < _stage ? "Completado" : index > _stage ? "Pendiente" : _state).ToArray();

    internal string Update(string message, double? elapsed = null)
    {
        var now = elapsed ?? _clock.Elapsed.TotalSeconds;
        var lower = message.ToLowerInvariant();
        if (message == MapSkipped) _mapSkipped = true;
        if (lower.StartsWith("no se pudo actualizar el mapa")) _mapFailed = true;
        if (lower.Contains("mapa")) _stage = Math.Max(1, _stage);
        if (lower.Contains("minecraft") || lower.Contains("java") || lower.Contains("fabric"))
            _stage = 2;
        _state = lower.StartsWith("descargando") ? "Descargando" : lower.StartsWith("comprobando") || _stage == 0 ? "Comprobando" : "Preparando";
        var match = ByteProgress().Match(message);
        if (!match.Success || !long.TryParse(match.Groups[2].Value, out var done) ||
            !long.TryParse(match.Groups[3].Value, out var total) || total <= 0) return "";
        var transfer = match.Groups[1].Value;
        if (_transfer != transfer || done < _lastBytes)
        {
            _transfer = transfer;
            _lastBytes = done;
            _lastSample = now;
            _rate = 0;
            return "";
        }
        var interval = now - _lastSample;
        if (interval >= .7)
        {
            var speed = (done - _lastBytes) / interval;
            _rate = _rate <= 0 ? speed : .65 * _rate + .35 * speed;
            _lastBytes = done;
            _lastSample = now;
        }
        if (_rate < 1 || done >= total) return "";
        var speedText = _rate >= 1048576 ? $"{_rate / 1048576:0.0} MB/s" : $"{_rate / 1024:0} KB/s";
        var seconds = (total - done) / _rate;
        var eta = seconds >= 3600 ? $"{Math.Ceiling(seconds / 3600):0} h" : seconds >= 60
            ? $"{Math.Ceiling(seconds / 60):0} min" : $"{Math.Ceiling(seconds):0} s";
        return $"{speedText}  ·  Quedan ~{eta}";
    }
}
