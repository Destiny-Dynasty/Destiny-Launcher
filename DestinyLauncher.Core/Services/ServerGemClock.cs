using System.Diagnostics;

namespace DestinyLauncher.Services;

// Render-ServerGem.py packs a repeating sixth-turn into ten columns by six rows.
internal sealed class ServerGemClock
{
    internal const int FrameCount = 60;
    private const int FramesPerSecond = 30;
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(1d / FramesPerSecond);
    private readonly Stopwatch _elapsed = new();
    internal int Frame => (int)(_elapsed.ElapsedTicks * FramesPerSecond / Stopwatch.Frequency % FrameCount);
    internal static (int X, int Y) Offset(int frame) => (-24 * (frame % 10), -30 * (frame % FrameCount / 10));
    internal void Resume() => _elapsed.Start();
    internal void Pause() => _elapsed.Stop();
}
