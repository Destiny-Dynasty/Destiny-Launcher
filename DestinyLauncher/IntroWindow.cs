using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DestinyLauncher.Services;

namespace DestinyLauncher;

/// <summary>A short, codec-independent, per-pixel transparent startup animation.</summary>
internal sealed class IntroWindow : Window
{
    internal const int FrameCount = IntroFrameBuffer<BitmapSource>.FrameCount;
    internal const double FramesPerSecond = IntroFrameBuffer<BitmapSource>.FramesPerSecond;
    private readonly Image _image;
    private BitmapSource[] _frames;
    private IntroFrameBuffer<BitmapSource>? _streamFrames;
    private readonly Stopwatch _clock = new();
    private readonly TaskCompletionSource<bool> _completion = new();
    private int _frame = -1;
    private readonly List<double> _sourceChanges = new(FrameCount);
    internal bool IsPlaying { get; private set; }

    internal IntroWindow(BitmapSource[] frames)
    {
        _frames = frames;
        Title = "Destiny · Iniciando";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = Height = Math.Min(360, Math.Min(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height) * .7);
        _image = new Image { Source = frames[0], Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Content = _image;
        ContentRendered += StartPlayback;
        MouseLeftButtonDown += (_, _) => Finish(true);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Finish(true); } };
        Closed += (_, _) => { Finish(false); _image.Source = null; _frames = []; _streamFrames?.Dispose(); _streamFrames = null; Content = null; };
    }

    internal static async Task<IntroWindow> CreateAsync()
    {
        var frames = await IntroFrameBuffer<BitmapSource>.OpenAsync(
            () => typeof(IntroWindow).Assembly.GetManifestResourceStream("DestinyLauncher.Assets.Intro.emblem.zip")
                ?? throw new FileNotFoundException("No se encontró la animación de inicio."),
            stream =>
            {
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                frame.Freeze();
                return frame;
            });
        try { return new IntroWindow([frames.Current]) { _streamFrames = frames, _frames = [] }; }
        catch { frames.Dispose(); throw; }
    }

    internal static Task<BitmapSource[]> LoadFramesAsync() => Task.Run(() =>
    {
        using var stream = typeof(IntroWindow).Assembly.GetManifestResourceStream("DestinyLauncher.Assets.Intro.emblem.zip")
            ?? throw new FileNotFoundException("No se encontró la animación de inicio.");
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var frames = new BitmapSource[FrameCount];
        for (var i = 0; i < frames.Length; i++)
        {
            using var png = (archive.GetEntry($"{i:0000}.png") ?? throw new InvalidDataException("Intro incompleta.")).Open();
            // Zip entries are not seekable; give WIC a complete seekable source
            // so OnLoad really finishes decoding before crossing UI threads.
            using var buffer = new MemoryStream();
            png.CopyTo(buffer);
            buffer.Position = 0;
            var bitmap = BitmapDecoder.Create(buffer, BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad).Frames[0];
            bitmap.Freeze(); // Decode off the UI thread; no open archive/file handles survive.
            frames[i] = bitmap;
        }
        return frames;
    });

    internal Task<bool> PlayAsync()
    {
        Show();
        return _completion.Task;
    }

    private void StartPlayback(object? sender, EventArgs e)
    {
        if (_completion.Task.IsCompleted || IsPlaying) return;
        IsPlaying = true;
        _sourceChanges.Add(0);
        _clock.Start();
        CompositionTarget.Rendering += RenderFrame;
    }

    private void RenderFrame(object? sender, EventArgs e)
    {
        var elapsed = _clock.Elapsed.TotalSeconds;
        var index = (int)(elapsed * FramesPerSecond);
        if (index >= (_streamFrames is not null ? FrameCount : _frames.Length)) { Finish(true); return; }
        if (_streamFrames is not null)
        {
            var previous = _streamFrames.Current;
            _streamFrames.Advance(index, frame => _image.Source = frame);
            // Count at most one change per render, even if the decoder caught up several frames.
            if (previous != _streamFrames.Current) _sourceChanges.Add(elapsed * 1000);
            return;
        }
        if (index == _frame) return;
        _frame = index;
        _image.Source = _frames[index];
    }

    internal string PlaybackSummary()
    {
        var gaps = _sourceChanges.Zip(_sourceChanges.Skip(1), (a, b) => b - a);
        return FormattableString.Invariant($"Aurora WPF: {_sourceChanges.Count}/{FrameCount} frames, {_sourceChanges.Count(t => t < 1250)} in first 1250 ms, longest gap {gaps.DefaultIfEmpty().Max():F1} ms, elapsed {_clock.ElapsedMilliseconds} ms");
    }

    private void Finish(bool proceed)
    {
        CompositionTarget.Rendering -= RenderFrame;
        _clock.Stop();
        IsPlaying = false;
        _completion.TrySetResult(proceed);
    }
}
