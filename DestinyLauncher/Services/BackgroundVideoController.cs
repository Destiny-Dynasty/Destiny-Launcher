using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DestinyLauncher.Services;

/// <summary>One native media decoder with a bounded startup check.</summary>
internal sealed class BackgroundVideoController : IDisposable
{
    private readonly MediaElement _video;
    private readonly Image _poster;
    private readonly DispatcherTimer _startup = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private int _attempts;
    private bool _ready, _retried;
    private readonly Window _window;
    private readonly LauncherPaths _paths;
    private readonly Func<bool> _allowed;
    private readonly Action<Exception> _reportError;
    private readonly CancellationTokenSource _lifetime = new();
    private Task<string>? _sourceTask;
    private bool _enabled, _opening, _failed, _disposed;
    private readonly HashSet<Window> _ownedWindows = [];

    internal bool Enabled { get => _enabled; set { _enabled = value; Update(); } }
    internal bool IsOpen { get; private set; }
    internal bool IsPlaying { get; private set; }
    internal int CompletedLoops { get; private set; }
    internal Exception? LastError { get; private set; }
    // The isolated decoder audit can supply focus without taking it from the
    // user. Normal launcher sessions always use the window's native IsActive.
    internal Func<bool> HasPlaybackFocus { get; set; }

    internal BackgroundVideoController(MediaElement video, Image poster, Window window, LauncherPaths paths,
        Func<bool> allowed, Action<Exception> reportError, bool enabled)
    {
        _poster = poster;
        _startup.Tick += CheckFirstFrame;
        _video = video; _window = window; _paths = paths;
        _allowed = allowed; _reportError = reportError; _enabled = enabled;
        HasPlaybackFocus = () => HasPlaybackFocusIn(_window, window => window.IsActive);
        _video.MediaOpened += MediaOpened;
        _video.MediaEnded += MediaEnded;
        _video.MediaFailed += MediaFailed;
        _video.IsVisibleChanged += VisibilityChanged;
        _window.Loaded += WindowChanged;
        _window.Activated += WindowChanged;
        _window.Deactivated += WindowChanged;
        _window.StateChanged += WindowChanged;
        _window.IsVisibleChanged += VisibilityChanged;
        SystemParameters.StaticPropertyChanged += PreferenceChanged;
    }

    private bool CanPlay => !_disposed && _enabled && !_failed && _window.IsLoaded
        && HasPlaybackFocus() && _window.IsVisible && _window.WindowState == WindowState.Normal
        && _video.IsVisible && _allowed() && SystemParameters.ClientAreaAnimation;

    internal void Update() => _ = UpdateAsync();

    private async Task UpdateAsync()
    {
        if (_disposed) return;
        if (!CanPlay)
        {
            // Keep the source and decoded frame when Home is temporarily hidden.
            // Reopening the decoder on every tab change exposes a black startup frame.
            // Game operations and hiding the launcher still release the decoder.
            var preserveFrame = _enabled && !_failed && _allowed() && SystemParameters.ClientAreaAnimation
                && (_window.WindowState == WindowState.Minimized || _window.IsVisible);
            if (!preserveFrame) ClosePlayer();
            else if (IsOpen && IsPlaying) { _startup.Stop(); _video.Pause(); IsPlaying = false; }
            return;
        }
        if (IsOpen)
        {
            if (!IsPlaying)
            {
                _video.Play();
                IsPlaying = true;
                if (!_ready) _startup.Start();
            }
            return;
        }
        if (_opening) return;
        _opening = true;
        try
        {
            // WPF media needs a local file. Extract the embedded clip once, to
            // the launcher's own cache, without blocking the UI or game launch.
            var path = await (_sourceTask ??= Task.Run(() => MaterializeAsync(_lifetime.Token)));
            if (!CanPlay) return;
            IsOpen = true;
            _video.Source = new Uri(path);
            _video.Play(); IsPlaying = true;
            _startup.Start();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        { Fail(ex); }
        finally { _opening = false; }
    }

    private async Task<string> MaterializeAsync(CancellationToken token)
    {
        await using var source = typeof(BackgroundVideoController).Assembly.GetManifestResourceStream(
            "DestinyLauncher.Assets.Video.reino-rayos-v6.mp4")
            ?? throw new IOException("Missing embedded background video.");
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(source, token)).ToLowerInvariant();
        source.Position = 0;
        var directory = Path.Combine(_paths.Cache, "background");
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, $"reino-{hash}.mp4");
        if (File.Exists(target) && new FileInfo(target).Length == source.Length) return target;
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var destination = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, FileOptions.Asynchronous))
                await source.CopyToAsync(destination, token);
            token.ThrowIfCancellationRequested();
            File.Move(temp, target, overwrite: true);
            return target;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private void MediaOpened(object? sender, RoutedEventArgs e)
    {
        if (_disposed || !IsOpen) return;
        if (!_video.HasVideo) { Fail(new NotSupportedException("Background clip contains no playable video.")); return; }
        _video.Opacity = 1;
        Update();
    }

    // MediaOpened only signals metadata. Keep the still in front until the
    // decoder produces a moving, non-black frame of this daylight scene.
    private void CheckFirstFrame(object? sender, EventArgs e)
    {
        if (!CanPlay) { Update(); return; }
        if (++_attempts > 100)
        {
            if (!_retried)
            {
                _retried = true;
                ClosePlayer();
                Update();
                return;
            }
            Fail(new TimeoutException("Background video did not produce a visible frame."));
            return;
        }
        if (_video.Opacity == 0 || _video.Position.TotalMilliseconds < 80) return;
        try
        {
            if (!HasVisibleFrame()) return;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            Fail(ex);
            return;
        }
        _startup.Stop();
        _ready = true;
        _retried = false;
        _poster.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180)));
    }

    private bool HasVisibleFrame()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(_video) { AutoLayoutContent = false }, null, new Rect(0, 0, 16, 9));
        var sample = new RenderTargetBitmap(16, 9, 96, 96, PixelFormats.Pbgra32);
        sample.Render(visual);
        var pixels = new byte[16 * 9 * 4];
        sample.CopyPixels(pixels, 16 * 4, 0);
        // The green channel is well above black across the lit sky.
        for (int i = 1; i < pixels.Length; i += 4)
            if (pixels[i] > 40) return true;
        return false;
    }

    private void MediaEnded(object? sender, RoutedEventArgs e)
    {
        if (!CanPlay) { Update(); return; }
        CompletedLoops++;
        _video.Position = TimeSpan.Zero;
        _video.Play();
    }

    private void MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    { if (!_disposed && IsOpen) Fail(e.ErrorException); }

    private void Fail(Exception exception)
    {
        if (_disposed || _failed) return;
        LastError = exception; _failed = true;
        ClosePlayer(); _reportError(exception);
    }

    private void ClosePlayer()
    {
        if (!IsOpen) return;
        _startup.Stop();
        _attempts = 0;
        _ready = false;
        _poster.BeginAnimation(UIElement.OpacityProperty, null);
        IsOpen = false; IsPlaying = false;
        _video.Opacity = 0;
        _video.Close(); _video.Source = null;
    }

    internal static bool HasPlaybackFocusIn(Window window, Func<Window, bool> isActive) => isActive(window)
        || window.OwnedWindows.Cast<Window>().Any(child => HasPlaybackFocusIn(child, isActive));

    private void ObserveOwnedWindows(Window window)
    {
        foreach (Window child in window.OwnedWindows)
        {
            if (_ownedWindows.Add(child))
            {
                child.Activated += WindowChanged;
                child.Deactivated += WindowChanged;
                child.Closed += OwnedWindowClosed;
            }
            ObserveOwnedWindows(child);
        }
    }

    private void OwnedWindowClosed(object? sender, EventArgs e)
    {
        if (sender is Window child)
        {
            child.Activated -= WindowChanged;
            child.Deactivated -= WindowChanged;
            child.Closed -= OwnedWindowClosed;
            _ownedWindows.Remove(child);
        }
        WindowChanged(sender, e);
    }

    private void WindowChanged(object? sender, EventArgs e)
    {
        // Activation transfers to an owned modal after the owner deactivates.
        // Evaluate once WPF has completed that transfer instead of pausing in between.
        _window.Dispatcher.InvokeAsync(() =>
        {
            if (_disposed) return;
            ObserveOwnedWindows(_window);
            Update();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }
    private void VisibilityChanged(object? sender, DependencyPropertyChangedEventArgs e) => Update();
    private void PreferenceChanged(object? sender, PropertyChangedEventArgs e)
    { if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation)) _window.Dispatcher.InvokeAsync(Update); }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _lifetime.Cancel();
        foreach (var child in _ownedWindows)
        {
            child.Activated -= WindowChanged; child.Deactivated -= WindowChanged; child.Closed -= OwnedWindowClosed;
        }
        _ownedWindows.Clear();
        _video.MediaOpened -= MediaOpened; _video.MediaEnded -= MediaEnded; _video.MediaFailed -= MediaFailed;
        _video.IsVisibleChanged -= VisibilityChanged;
        _window.Loaded -= WindowChanged; _window.Activated -= WindowChanged;
        _window.Deactivated -= WindowChanged; _window.StateChanged -= WindowChanged;
        _window.IsVisibleChanged -= VisibilityChanged;
        SystemParameters.StaticPropertyChanged -= PreferenceChanged;
        ClosePlayer();
        // An extraction in flight still owns the cancellation token; the small
        // CTS can be disposed once that task has observed cancellation.
        if (_sourceTask is { IsCompleted: false } sourceTask)
            _ = sourceTask.ContinueWith(_ => _lifetime.Dispose(), TaskScheduler.Default);
        else _lifetime.Dispose();
    }
}
