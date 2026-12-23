using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DestinyLauncher.Models;

internal sealed partial class LaunchDownloadInfo(bool installOnly = false)
{
    private static readonly string[] Stages = ["Mods y configuraciones", "Paquetes del mapa", "Preparación de Minecraft"];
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
    private LaunchStep[]? _steps;

    [GeneratedRegex(@"^(Descargando .+) · (\d+)/(\d+) bytes$")]
    private static partial Regex ByteProgress();

    private static readonly string[] InstallStages = [Stages[2], Stages[0], Stages[1]];
    internal LaunchStep[] Steps => _steps ??= (installOnly ? InstallStages : Stages).Select((title, index) => new LaunchStep(title,
        title == Stages[1] && _mapSkipped ? "Omitido" : title == Stages[1] && _mapFailed ? "Sin actualizar"
        : index < _stage ? "Completado" : index > _stage ? "Pendiente" : _state)).ToArray();

    internal void Pause()
    {
        _state = "En pausa";
        _steps = null;
        _transfer = null; // The next speed sample must not include time spent paused.
    }

    internal string Update(string message, double? elapsed = null)
    {
        var now = elapsed ?? _clock.Elapsed.TotalSeconds;
        var lower = message.ToLowerInvariant();
        var previousSteps = (_stage, _state, _mapSkipped, _mapFailed);
        if (message == MapSkipped) _mapSkipped = true;
        if (lower.StartsWith("no se pudo actualizar el mapa")) _mapFailed = true;
        if (lower.Contains("mapa")) _stage = Math.Max(installOnly ? 2 : 1, _stage);
        if (installOnly && message == "Preparando modpack") _stage = 1;
        if (!installOnly && (lower.Contains("minecraft") || lower.Contains("java") || lower.Contains("fabric")))
            _stage = 2;
        _state = lower.StartsWith("descargando") ? "Descargando" : lower.StartsWith("comprobando") || _stage == (installOnly ? 1 : 0) ? "Comprobando" : "Preparando";
        if (previousSteps != (_stage, _state, _mapSkipped, _mapFailed)) _steps = null;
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

internal sealed record LaunchStep(string Title, string Status)
{
    public bool Active => Status is "En pausa" or "Descargando" or "Preparando" or "Comprobando";
    public int MarkerSize => Active ? 19 : 16;
    // The ring and the 12-unit glyph share the center of the 30 × 27 canvas.
    public double MarkerLeft => (30 - MarkerSize) / 2d;
    public double MarkerTop => (27 - MarkerSize) / 2d;
    public double MarkerStroke => Active ? 1.5 : 1;
    public string MarkerFill => Active ? "#312617" : "#181914";
    public string Outline => Status switch
    {
        "Completado" => "#8F7943",
        "Sin actualizar" => "#AF8B53",
        "Omitido" or "Pendiente" => "#69655E",
        _ => "#F3C06B"
    };
    public string Accent => Status switch
    {
        "Completado" => "#C1AE79",
        "Sin actualizar" => "#D8AE7D",
        "Omitido" or "Pendiente" => "#ACA79C",
        _ => "#F1C273"
    };
    public string Glyph => Status switch
    {
        "Completado" => "M 2,6 L 5,9 10,3",
        "En pausa" => "M 4,2.5 V 9.5 M 8,2.5 V 9.5",
        "Descargando" => "M 6,1.7 V 7.8 M 3.4,5.3 L 6,7.8 8.6,5.3 M 2.9,10.3 H 9.1",
        "Comprobando" or "Preparando" => "M 6,2 A 4,4 0 1 1 6,10 A 4,4 0 1 1 6,2 M 6,3.7 V 6 L 7.7,7",
        "Sin actualizar" => "M 6,2 V 7 M 6,9.5 V 10",
        "Omitido" => "M 3,6 H 9",
        _ => "M 0,0"
    };
}
