using System.Globalization;
using DestinyLauncher.Services;

namespace DestinyLauncher.Models;

internal sealed class SessionHistoryPresentation(LocalSessions.Summary summary, string? player)
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    internal const string ClockIcon = "M12 2 A10 10 0 1 1 12 22 A10 10 0 1 1 12 2 M12 6 V12 L16.5 14";
    // The dial is clipped by the statistics card. Its upper and left ticks remain visible.
    internal const string ClockDial = "M90 3 A87 87 0 1 1 90 177 A87 87 0 1 1 90 3 " +
        "M90 8 A82 82 0 1 1 90 172 A82 82 0 1 1 90 8 " +
        "M90 30 A60 60 0 1 1 90 150 A60 60 0 1 1 90 30 " +
        "M90 8 V29 M131 19 L120 38 M161 49 L143 60 M172 90 H151 M161 131 L143 120 " +
        "M131 161 L120 142 M90 172 V151 M49 161 L60 142 M19 131 L38 120 M8 90 H29 " +
        "M19 49 L38 60 M49 19 L60 38 M69 11 L71 19 M32 32 L38 38 M11 69 L19 71 M11 111 L19 109 " +
        "M32 148 L38 142 M69 169 L71 161 M111 11 L109 19 M148 32 L142 38";
    internal const string ClockHands = "M89 89 L54 62 L69 80 L88 92 Z M89 91 L133 44 L115 72 L91 94 Z " +
        "M90 86 A4 4 0 1 1 90 94 A4 4 0 1 1 90 86 " +
        "M13 80 L27 89 M14 89 L26 80 M13 94 H27 M28 142 L35 128 L40 142 M39 147 L46 133 L51 147 " +
        "M53 20 L60 35 M57 18 L64 33 M64 15 L69 30 M79 11 L84 25 L88 11 M89 11 L94 25 L99 11";

    public string Player { get; } = string.IsNullOrWhiteSpace(player) ? "Perfil actual" : player;
    public string TotalTime { get; } = LocalSessions.Duration(summary.Seconds);
    public string SessionCount { get; } = summary.Played.ToString("N0", Spanish);
    public string SessionLabel { get; } = summary.Played == 1 ? "Sesión iniciada" : "Sesiones iniciadas";
    public string Dial => ClockDial;
    public string Hands => ClockHands;
    public bool IsEmpty => History.Length == 0;
    public SessionHistoryRow[] History { get; } = summary.History.Select(session => new SessionHistoryRow(session,
        session.Started.ToLocalTime().ToString("d/M/yyyy · h:mm tt", Spanish))).ToArray();
}

internal sealed record SessionHistoryRow(LocalSessions.Session Session, string Date)
{
    public string Edition => Session.Edition;
    public string Duration => LocalSessions.Duration(Session.Seconds);
    public string Status => Session.ExitCode is { } code && code != 0 ? $"{Session.Result} ({code})" : Session.Result;
    public bool UseEmblem => Edition is not ("Destiny Lite" or "Destiny Staff");
    public string EditionIcon => Edition switch
    {
        "Destiny Lite" => "M3 22 L7 18 C7 8 12 6 21 2 C21 13 17 19 8 19 L4 23 Z",
        "Destiny Staff" => "M12 2 L21 5 V11 C21 17 17 20 12 23 C7 20 3 17 3 11 V5 Z",
        _ => "M0 0"
    };
    public string EditionDetail => Edition switch
    {
        "Destiny Lite" => "M7 19 C10 14 14 11 19 5 M11 14 L11 10 M13 13 L17 13",
        "Destiny Staff" => "M12 6 L14 10 L18 11 L15 14 L15.5 18 L12 16 L8.5 18 L9 14 L6 11 L10 10 Z",
        _ => "M0 0"
    };
    public string StatusIcon => Session.Result switch
    {
        "Completado" => "M3 8 L6.5 11.5 L13 4.5",
        "Cancelado" => "M4 4 L12 12 M12 4 L4 12",
        _ => "M8 2 L14 13 H2 Z M8 6 V9 M8 11 H8.1"
    };
    public string BadgeFill => Session.Result switch
    {
        "Completado" => "#34412A",
        "Cancelado" => "#2B2D29",
        _ => "#392B17"
    };
    public string BadgeBorder => Session.Result switch
    {
        "Completado" => "#727C56",
        "Cancelado" => "#686A60",
        _ => "#94703A"
    };
    public string BadgeText => Session.Result switch
    {
        "Completado" => "#E4E6C9",
        "Cancelado" => "#D1D0C5",
        _ => "#F5D28B"
    };
}
