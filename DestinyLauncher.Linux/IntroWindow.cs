using System.Diagnostics;
using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using DestinyLauncher.Services;
using VLC = LibVLCSharp.Shared;

namespace DestinyLauncher.Linux;

/// <summary>The original Windows startup animation, rendered without a video codec.</summary>
internal sealed class IntroWindow : Window
{
    private const int FrameCount = IntroFrameBuffer<Bitmap>.FrameCount;
    private const double FramesPerSecond = IntroFrameBuffer<Bitmap>.FramesPerSecond;
    private readonly IntroFrameBuffer<Bitmap> _frames;
    private readonly Image _image;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(1000.0 / FramesPerSecond) };
    private readonly Stopwatch _clock = new();
    private readonly Func<Control> _showLauncher;
    private readonly ScaleTransform _shrink = new();
    private Control? _home;
    private bool _finished;

    private readonly IntroCue? _cue;

    internal IntroWindow(bool soundEnabled, Func<Control> showLauncher)
    {
        WaylandProperties.SetAppId(this, "destiny-launcher");
        _showLauncher = showLauncher;
        Title = "Destiny · Iniciando";
        Width = Height = 360;
        CanResize = false;
        ShowInTaskbar = false;
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        _frames = IntroFrameBuffer<Bitmap>.OpenAsync(
            () => typeof(IntroWindow).Assembly.GetManifestResourceStream("DestinyLauncher.Intro.emblem.zip")
                ?? throw new FileNotFoundException("No se encontró la animación de inicio."),
            stream => new Bitmap(stream), frame => frame.Dispose()).GetAwaiter().GetResult();
        _image = new Image { Source = _frames.Current, Stretch = Stretch.Uniform };
        Content = _image;
        _cue = soundEnabled ? IntroCue.Prepare() : null;
        Opened += (_, _) => { _cue?.Play(); _clock.Start(); _timer.Start(); };
        _timer.Tick += (_, _) =>
        {
            var index = (int)(_clock.Elapsed.TotalSeconds * FramesPerSecond);
            if (_home is not null)
            {
                var elapsed = _clock.Elapsed.TotalMilliseconds;
                var state = IntroTiming.Reveal(elapsed);
                _home.Opacity = state.Window;
                _image.Opacity = state.Emblem;
                _shrink.ScaleX = _shrink.ScaleY = state.Scale;
                if (elapsed >= IntroTiming.RevealMilliseconds) Finish();
            }
            else if (index >= FrameCount)
            {
                _image.RenderTransform = _shrink;
                _home = _showLauncher();
                _clock.Restart();
            }
            else _frames.Advance(index, frame => _image.Source = frame);
        };
        PointerPressed += (_, _) => Finish();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Finish(); } };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _cue?.Dispose();
            if (_home is not null) _home.Opacity = 1;
            _image.Source = null;
            _frames.Dispose();
        };
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        _timer.Stop();
        (_home ??= _showLauncher()).Opacity = 1;
        Close();
    }
}

// Keep audio independent of the muted video player and optional on machines without VLC.
internal sealed class IntroCue : IDisposable
{
    private Stream? _stream;
    private VLC.LibVLC? _engine;
    private VLC.MediaPlayer? _player;
    private VLC.StreamMediaInput? _input;
    private VLC.Media? _media;

    internal static IntroCue? Prepare()
    {
        var cue = new IntroCue();
        try
        {
            cue._stream = typeof(IntroCue).Assembly.GetManifestResourceStream("DestinyLauncher.Intro.Destello.wav");
            if (cue._stream is null) return null;
            VLC.Core.Initialize();
            cue._engine = new VLC.LibVLC("--no-video", "--quiet");
            cue._input = new VLC.StreamMediaInput(cue._stream);
            cue._media = new VLC.Media(cue._engine, cue._input);
            cue._player = new VLC.MediaPlayer(cue._engine);
            return cue;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Audio de Aurora omitido: {ex.Message}");
            cue.Dispose();
            return null;
        }
    }

    internal void Play()
    {
        try { _player?.Play(_media!); }
        catch (Exception ex) { Trace.WriteLine($"Audio de Aurora omitido: {ex.Message}"); }
    }

    public void Dispose()
    {
        _player?.Stop();
        _player?.Dispose();
        _media?.Dispose();
        _input?.Dispose();
        _engine?.Dispose();
        _stream?.Dispose();
    }
}
