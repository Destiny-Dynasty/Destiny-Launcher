namespace DestinyLauncher.Services;

internal static class IntroTiming
{
    internal const int FrameCount = 156;
    internal const double FramesPerSecond = 60;
    internal const double RevealMilliseconds = 450;

    // Ease both ends and let the window take shape before the medallion recedes.
    internal static (double Window, double Emblem, double Scale) Reveal(double elapsedMs)
    {
        static double Smooth(double t) => t * t * (3 - 2 * t);
        var t = Math.Clamp(elapsedMs / RevealMilliseconds, 0, 1);
        var fade = Smooth(Math.Clamp((t - .08) / .86, 0, 1));
        return (Smooth(t), 1 - fade, 1 - .12 * fade);
    }
}
