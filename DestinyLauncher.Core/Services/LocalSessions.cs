using System.Diagnostics;
using System.Text.Json;
using DestinyLauncher.Models;

namespace DestinyLauncher.Services;

internal sealed class LocalSessions(LauncherPaths paths)
{
    internal sealed record Session(Guid Id, string Profile, string Edition, DateTimeOffset Started, long Seconds, string Result, int? ExitCode);
    internal sealed record Summary(long Seconds, int Played, Session[] History);
    private sealed record Totals(long Seconds, int Played);
    private sealed record Store(List<Session> History, Dictionary<string, Totals> Totals);
    internal sealed class Attempt
    {
        internal Stopwatch LaunchClock { get; } = Stopwatch.StartNew();
        internal required Session Entry { get; init; }
        internal Stopwatch? GameClock { get; private set; }
        internal void GameStarted() => GameClock ??= Stopwatch.StartNew();
    }

    private string FilePath => Path.Combine(paths.Root, "sessions.json");
    private static string Profile(LauncherConfig config) => string.IsNullOrWhiteSpace(config.MicrosoftAccountId)
        ? "offline:" + (config.PlayerName ?? "").ToUpperInvariant() : "microsoft:" + config.MicrosoftAccountId.ToUpperInvariant();

    internal Attempt Begin(LauncherConfig config, string edition)
    {
        var entry = new Session(Guid.NewGuid(), Profile(config), edition, DateTimeOffset.Now, 0, "Interrumpido", null);
        Write(store => store.History.Insert(0, entry));
        return new Attempt { Entry = entry };
    }

    internal void Finish(Attempt attempt, string result, int? code)
    {
        var entry = attempt.Entry with { Seconds = (long)(attempt.GameClock ?? attempt.LaunchClock).Elapsed.TotalSeconds, Result = result, ExitCode = code };
        Write(store =>
        {
            var index = store.History.FindIndex(item => item.Id == entry.Id);
            if (index >= 0)
            {
                if (store.History[index].Result != "Interrumpido") return;
                store.History[index] = entry;
            }
            else store.History.Insert(0, entry);
            if (attempt.GameClock is null) return;
            var previous = store.Totals.GetValueOrDefault(entry.Profile) ?? new Totals(0, 0);
            store.Totals[entry.Profile] = new Totals(previous.Seconds + entry.Seconds, previous.Played + 1);
        });
    }

    internal Summary Read(LauncherConfig config)
    {
        try
        {
            var store = Load();
            var profile = Profile(config);
            var total = store.Totals.GetValueOrDefault(profile) ?? new Totals(0, 0);
            return new Summary(total.Seconds, total.Played, store.History.Where(item => item.Profile == profile).Take(25).ToArray());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { return new Summary(0, 0, []); }
    }

    private Store Load()
    {
        InstallationDataService.RejectLinks(FilePath);
        if (!File.Exists(FilePath)) return new Store([], []);
        using var stream = File.OpenRead(FilePath);
        if (stream.Length > 512 * 1024) throw new InvalidDataException("Historial demasiado grande.");
        var store = JsonSerializer.Deserialize<Store>(stream);
        return store is { History: not null, Totals: not null } && store.History.All(item => item is not null)
            ? store : throw new InvalidDataException("Historial inválido.");
    }

    private void Write(Action<Store> change)
    {
        var temp = FilePath + "." + Guid.NewGuid().ToString("N");
        try
        {
            var store = Load();
            change(store);
            if (store.History.Count > 100) store.History.RemoveRange(100, store.History.Count - 100);
            Directory.CreateDirectory(paths.Root);
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(store));
            File.Move(temp, FilePath, true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { }
        finally { try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    internal static string Duration(long seconds)
    {
        var duration = TimeSpan.FromSeconds(seconds);
        return duration.TotalHours >= 1 ? $"{(long)duration.TotalHours} h {duration.Minutes:D2} min"
            : duration.TotalMinutes >= 1 ? $"{duration.Minutes} min {duration.Seconds:D2} s" : $"{duration.Seconds} s";
    }
}
