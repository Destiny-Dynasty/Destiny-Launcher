using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using DestinyLauncher;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

internal static partial class Program
{
    private static readonly List<string> Passed = [];
    private static readonly List<string> Skipped = [];
    private static string _output = "";
    private static bool _remoteSkin;
    private static bool _newsArtwork;
    private static bool _recordVideo;
    [STAThread]
    private static int Main(string[] args)
    {
        // A real, isolated child process exercises OS exit notifications without installing
        // Minecraft, starting Java, or reading any of the player's files.
        if (args.Length == 2 && args[0] == "--startup-tree")
        {
            using var child = StartGameFixture(20000, 0);
            File.WriteAllText(args[1], child.Id.ToString());
            Thread.Sleep(20000);
            return 0;
        }
        if (args.Length == 3 && args[0] == "--game-process")
        {
            Thread.Sleep(int.Parse(args[1]));
            return int.Parse(args[2]);
        }
        _output = Path.GetFullPath(args.FirstOrDefault() ?? "artifacts/ui-refinement");
        _remoteSkin = args.Contains("--remote-skin");
        _newsArtwork = args.Contains("--news-artwork");
        _recordVideo = args.Contains("--record-video");
        Directory.CreateDirectory(_output);
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/DestinyLauncher;component/Themes/DestinyTheme.xaml", UriKind.Relative) });
        application.Startup += async (_, _) =>
        {
            try
            {
                if (args.Contains("--memory-only")) await AuditMemory();
                else if (args.Contains("--file-access-only")) await AuditFileAccessDialog();
                else if (args.Contains("--launcher-features")) await CaptureLauncherFeatures();
                else if (args.Contains("--resources-only")) await AuditClosedWindows();
                else if (args.Contains("--parity-reference")) await AuditParityReference();
                else if (args.Contains("--accounts-only")) await AuditAccountFlow();
                else if (args.Contains("--profile-only")) await AuditProfileEditor();
                else if (args.Contains("--microsoft-ui-only")) await AuditMicrosoftProfile();
                else if (args.Contains("--microsoft-webview-only")) await AuditMicrosoftWebView();
                else if (args.Contains("--discord-only")) await AuditDiscord();
                else if (args.Contains("--update-only")) await AuditUpdateWindow();
                else if (args.Contains("--live-anonymous-install")) await AuditAnonymousInstall();
                else if (args.Contains("--uninstall-only")) await AuditUninstall();
                else if (args.Contains("--progress-only")) await AuditDownloadProgress();
                else if (args.Contains("--intro-only")) await AuditIntro();
                else if (args.Contains("--video-only")) await AuditVideo();
                else if (args.Contains("--headless")) await AuditHeadless();
                else if (args.Contains("--lifecycle-only")) await AuditGameLifetime();
                else await Audit();
                File.WriteAllText(Path.Combine(_output, "ui-test-results.json"), JsonSerializer.Serialize(new { passed = Passed.Count, checks = Passed, skipped = Skipped, note = "State fixtures and WPF render targets; DPI images do not change the Windows display setting." }, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"PASS: {Passed.Count} UI assertions; captures at {_output}");
                application.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); application.Shutdown(1); }
        };
        return application.Run();
    }

    private static async Task AuditVideo()
    {
        var window = new MainWindow(previewMode: true, dataRoot: Path.Combine(_output, "isolated-data"))
            { Title = "Destiny Launcher - Video test", ShowInTaskbar = _recordVideo, ShowActivated = _recordVideo };
        if (!_recordVideo) { window.WindowStartupLocation = WindowStartupLocation.Manual; window.Left = -32000; window.Top = -32000; }
        window.Show(); if (_recordVideo) window.Activate(); await Idle();
        var controller = window.BackgroundVideo;
        var playbackFocus = true;
        controller.HasPlaybackFocus = () => playbackFocus;
        var video = Get<MediaElement>(window, "HeroVideo");
        var poster = Get<Image>(window, "HeroPoster");
        Assert(poster.Opacity == 1 && Panel.GetZIndex(poster) >= Panel.GetZIndex(video)
            && ((Panel)poster.Parent).Children.IndexOf(poster) > ((Panel)video.Parent).Children.IndexOf(video),
            "The poster covers the decoder before playback");
        Assert(!controller.IsOpen && video.Source is null, "Ordinary preview does not open a video decoder");
        Assert(video.IsMuted && video.Volume == 0, "Background video is silent");
        async Task Until(Func<bool> ready, string name, int seconds = 12)
        {
            var clock = Stopwatch.StartNew();
            var nextTrace = TimeSpan.Zero;
            while (!ready() && clock.Elapsed.TotalSeconds < seconds)
            {
                if (controller.LastError is { } error) throw new Exception(name, error);
                if (clock.Elapsed >= nextTrace)
                {
                    File.AppendAllText(Path.Combine(_output, "video-trace.txt"),
                        $"{DateTime.UtcNow:O} {name}: active={window.IsActive}, open={controller.IsOpen}, playing={controller.IsPlaying}, position={video.Position.TotalSeconds:F3}, loops={controller.CompletedLoops}\n");
                    nextTrace = clock.Elapsed + TimeSpan.FromMilliseconds(500);
                }
                await Task.Delay(50);
            }
            Assert(ready(), name);
        }
        if (!SystemParameters.ClientAreaAnimation)
        {
            controller.Enabled = true; await Task.Delay(300);
            Assert(!controller.IsOpen, "Reduced-motion preference keeps the still image and decoder closed");
            Skipped.Add("Live decoding and loop test: system has reduced motion enabled.");
            window.Close(); return;
        }
        File.WriteAllText(Path.Combine(_output, "video-ready.txt"), "Waiting for optional window-only recorder.");
        if (_recordVideo) await Until(() => File.Exists(Path.Combine(_output, "recording.ready")), "Window recorder is ready", 40);
        controller.Enabled = true;
        await Until(() => video.NaturalVideoWidth == 1920 && video.Position.TotalSeconds > .3 && video.Opacity == 1,
            "Actual H.264 video decodes at 1920x1080 and advances");
        await Until(() => poster.Opacity == 0, "A decoded frame replaces the poster");
        Assert(video.NaturalVideoHeight == 1080 && video.NaturalDuration.HasTimeSpan
            && Math.Abs(video.NaturalDuration.TimeSpan.TotalSeconds - 12) < .1, "Embedded clip has the expected dimensions and real duration");
        var cache = Directory.GetFiles(Path.Combine(window.DataPaths.Cache, "background"), "*.mp4").Single();
        var timestamp = File.GetLastWriteTimeUtc(cache);
        using var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        var activeClock = Stopwatch.StartNew();
        await Until(() => controller.CompletedLoops >= 1 && video.Position.TotalSeconds > .3,
            "Playback loops naturally past the full 12-second clip", 25);
        var cpuOneCorePercent = (process.TotalProcessorTime - cpuBefore).TotalSeconds / activeClock.Elapsed.TotalSeconds * 100;
        playbackFocus = false; controller.Update(); await Task.Delay(250);
        Assert(!controller.IsPlaying && controller.IsOpen, "Losing playback focus pauses the existing decoder");
        var pausedPosition = video.Position;
        await Task.Delay(350);
        Assert(Math.Abs((video.Position - pausedPosition).TotalSeconds) < .1, "Paused playback position remains still");
        playbackFocus = true; controller.Update();
        await Until(() => controller.IsPlaying, "Returning focus resumes playback");
        var beforeMinimizeSource = video.Source;
        window.WindowState = WindowState.Minimized; await Task.Delay(200);
        Assert(controller.IsOpen && !controller.IsPlaying && ReferenceEquals(video.Source, beforeMinimizeSource)
            && video.Opacity == 1, "Minimizing preserves the paused decoder, source and last visible frame");
        var minimizedPosition = video.Position;
        await Task.Delay(300);
        Assert(Math.Abs((video.Position-minimizedPosition).TotalSeconds)<.1, "Minimized video does not continue decoding frames");
        window.WindowState = WindowState.Normal; if (_recordVideo) window.Activate();
        await Until(() => video.Opacity == 1 && controller.IsPlaying, "Restoring resumes the same video without reopening");
        Assert(ReferenceEquals(video.Source, beforeMinimizeSource), "Restore retains the same media source instead of seeking back to zero");
        for (var cycle = 0; cycle < 3; cycle++)
        {
            window.WindowState = WindowState.Minimized; await Task.Delay(180);
            window.WindowState = WindowState.Normal; if (_recordVideo) window.Activate(); await Task.Delay(180);
            Assert(controller.IsOpen && video.Opacity == 1 && ReferenceEquals(video.Source, beforeMinimizeSource),
                $"Minimize/restore cycle {cycle+1} preserves the video surface");
        }
        Get<Button>(window, "SettingsNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Idle();
        Assert(controller.IsOpen && !controller.IsPlaying && ReferenceEquals(video.Source, beforeMinimizeSource), "Settings pauses and retains the same decoder and source");
        Get<Button>(window, "HomeNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Until(() => controller.IsPlaying && video.Opacity == 1, "Home resumes the animated background");
        Assert(ReferenceEquals(video.Source, beforeMinimizeSource), "Returning Home does not reopen or replace the source");
        var modal = new Window { Owner = window, ShowActivated = false, ShowInTaskbar = false, Width = 200, Height = 100, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        modal.Show();
        var nested = new Window { Owner = modal, ShowActivated = false, ShowInTaskbar = false, Width = 150, Height = 80, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        nested.Show();
        Window? focused = nested;
        controller.HasPlaybackFocus = () => BackgroundVideoController.HasPlaybackFocusIn(window, candidate => ReferenceEquals(candidate, focused));
        controller.Update();
        var modalPosition = video.Position;
        await Task.Delay(350);
        Assert(controller.IsPlaying && video.Position > modalPosition && ReferenceEquals(video.Source, beforeMinimizeSource), "Nested owned modal keeps the original video playing");
        focused = null; controller.Update(); await Task.Delay(150);
        Assert(!controller.IsPlaying && controller.IsOpen, "Switching from an owned modal to another app still pauses video");
        focused = modal; controller.Update(); await Task.Delay(150);
        Assert(controller.IsPlaying, "Returning to an owned modal resumes playback");
        nested.Close(); modal.Close();
        controller.HasPlaybackFocus = () => playbackFocus;
        window.SetAuditProgress("Preparando Minecraft", .1); await Idle();
        Assert(!controller.IsOpen && poster.Opacity == 1, "Game preparation releases background video resources");
        window.EndAuditProgress();
        await Until(() => controller.IsPlaying && video.Opacity == 1, "End of operation restores background playback");
        window.Hide(); await Task.Delay(150);
        Assert(!controller.IsOpen, "Hidden background launcher keeps no open decoder");
        window.Show(); if (_recordVideo) window.Activate();
        await Until(() => controller.IsPlaying && video.Opacity == 1, "Showing the launcher restores playback");
        Assert(File.GetLastWriteTimeUtc(cache) == timestamp, "Repeated opens reuse the extracted file without rewriting it");
        video.Source = new Uri(Path.Combine(_output, "missing-video.mp4")); video.Play();
        var errorClock = Stopwatch.StartNew();
        while (controller.LastError is null && errorClock.Elapsed.TotalSeconds < 8) await Task.Delay(50);
        Assert(controller.LastError is not null && video.Opacity == 0 && poster.Opacity == 1 && !controller.IsOpen,
            "Decoder failure leaves the poster visible and closes playback without a dialog");
        File.WriteAllText(Path.Combine(_output, "video-metrics.json"), JsonSerializer.Serialize(new
        { cpuOneCorePercent, completedLoops = controller.CompletedLoops, cacheBytes = new FileInfo(cache).Length,
            note = "CPU is this test process during active playback, expressed as percent of one logical CPU; hardware dependent." }, new JsonSerializerOptions { WriteIndented = true }));
        if (_recordVideo)
        {
            var recordingWait = Stopwatch.StartNew();
            while (!File.Exists(Path.Combine(_output, "recording.done")) && recordingWait.Elapsed.TotalSeconds < 45) await Task.Delay(100);
            Assert(File.Exists(Path.Combine(_output, "recording.done")), "Window recording completed");
        }
        window.Close();
        Assert(!controller.IsOpen && !controller.IsPlaying, "Closing disposes the decoder");
    }

    private static async Task AuditIntro()
    {
        var frames = await IntroWindow.LoadFramesAsync();
        Assert(frames.Length == 156 && IntroWindow.FramesPerSecond == 60 && frames.All(f => f.IsFrozen && f.PixelWidth == 512 && f.PixelHeight == 512),
            "All 156 embedded alpha frames decode and can cross threads");
        var pixels = new byte[512 * 512 * 4];
        for (var index = 0; index < frames.Length; index++)
        {
            var converted = new FormatConvertedBitmap(frames[index], PixelFormats.Bgra32, null, 0);
            converted.CopyPixels(pixels, 512 * 4, 0);
            // The glow can reach a side of the frame. The corners must still show the desktop.
            byte Alpha(int x, int y) => pixels[(y * 512 + x) * 4 + 3];
            Assert(Alpha(0, 0) == 0 && Alpha(511, 0) == 0 && Alpha(0, 511) == 0 && Alpha(511, 511) == 0
                && Alpha(256, 256) == 255,
                $"Aurora frame {index}: transparent corners and opaque obsidian center");
        }
        IntroWindow MakeIntro() => new(frames)
        {
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000
        };
        var intro = MakeIntro();
        Assert(intro.AllowsTransparency && intro.WindowStyle == WindowStyle.None && !intro.ShowInTaskbar,
            "Intro is a transparent borderless window without a taskbar entry");
        var clock = Stopwatch.StartNew();
        Assert(await intro.PlayAsync(soundEnabled: false).WaitAsync(TimeSpan.FromSeconds(8)), "Natural intro completion proceeds to launcher");
        Assert(clock.Elapsed.TotalSeconds >= 2.59 && clock.Elapsed.TotalSeconds < 6 && !intro.IsPlaying,
            "Playback follows source duration and detaches rendering on completion");
        Assert(!intro.CueStarted, "Muted playback completes the animation without sound");
        intro.Close();
        Assert(intro.Content is null, "Closing the intro releases decoded image references");
        var skip = MakeIntro();
        var skipTask = skip.PlayAsync(soundEnabled: false);
        skip.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
            System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Assert(await skipTask && !skip.IsPlaying, "Click skips the intro and stops playback");
        skip.Close();
        var cancel = MakeIntro();
        var cancelTask = cancel.PlayAsync(soundEnabled: false);
        cancel.Close();
        Assert(!await cancelTask && !cancel.IsPlaying, "Closing the startup window cancels startup without a lingering renderer");

        var streamed = await IntroWindow.CreateAsync();
        streamed.ShowActivated = false; streamed.WindowStartupLocation = WindowStartupLocation.Manual; streamed.Left = streamed.Top = -32000;
        clock.Restart();
        Assert(await streamed.PlayAsync().WaitAsync(TimeSpan.FromSeconds(8)), "Bounded background intro decoding completes naturally");
        Assert(clock.Elapsed.TotalSeconds >= 2.59 && clock.Elapsed.TotalSeconds < 6 && !streamed.IsPlaying,
            "Streaming intro preserves duration and stops its rendering subscription");
        Assert(streamed.CueStarted, "Destello starts by default");
        var home = new MainWindow(previewMode: true, dataRoot: Path.Combine(_output, "intro-home"))
        { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        home.PrepareForIntro();
        var reveal = streamed.RevealAsync(home);
        if (SystemParameters.ClientAreaAnimation)
        {
            await Task.Delay(230);
            Capture(streamed, "fundido");
        }
        await reveal.WaitAsync(TimeSpan.FromSeconds(3));
        Assert(home.IsVisible && (!SystemParameters.ClientAreaAnimation || Descendants<Image>(streamed).Single().Opacity == 0),
            "Home replaces the transparent medallion after the fade");
        Assert(IntroTiming.Reveal(0) == (0, 1, 1) && IntroTiming.Reveal(450).Window == 1 && IntroTiming.Reveal(450).Emblem == 0,
            "The reveal has fully transparent and fully opaque endpoints");
        streamed.Close();
        home.OpenSection(LauncherSection.Settings);
        await Task.Delay(300);
        var page = (SettingsPage)Get<ContentControl>(home, "SettingsPageHost").Content;
        var toggle = Descendants<CheckBox>(page).Single(c =>
            System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "IntroSoundToggle");
        Assert(toggle.IsVisible && toggle.IsChecked == true && !page.HasChanges, "Startup sound is enabled in a fresh settings page");
        Capture(home, "sonido-inicio");
        toggle.IsChecked = false;
        Assert(page.HasChanges, "Muting only the intro is a pending edit");
        var store = new ConfigService(home.DataPaths);
        File.WriteAllText(home.DataPaths.ConfigFile, "{}");
        Assert(store.Load().IntroSoundEnabled, "Existing configs without a sound setting default to enabled");
        page.SaveRequested = config => { store.Save(config); page.MarkSaved(); return Task.CompletedTask; };
        Descendants<Button>(page).Single(b => Equals(b.Content, "Guardar ajustes"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Idle();
        var restored = new ConfigService(home.DataPaths).Load();
        Assert(!restored.IntroSoundEnabled, "Startup mute survives saving and reopening the config");
        var muted = MakeIntro();
        var mutedPlayback = muted.PlayAsync(restored.IntroSoundEnabled);
        await Task.Delay(200);
        Assert(muted.IsPlaying && !muted.CueStarted, "Saved mute silences only the audio");
        muted.Close();
        await mutedPlayback;
        home.Close();
        Assert(streamed.Content is null, "Streaming intro releases its frame buffer on close");
    }

    private static async Task Audit()
    {
        foreach (var (foreground, background) in new[] { ("Ink", "Canvas"), ("Muted", "Canvas"), ("Muted", "Panel"), ("GoldBright", "Panel"), ("Error", "Panel"), ("Success", "Panel") })
            Assert(Contrast(((SolidColorBrush)Application.Current.FindResource(foreground)).Color, ((SolidColorBrush)Application.Current.FindResource(background)).Color) >= 4.5, $"Readable contrast: {foreground} on {background}");

        var fixedShell = new MainWindow(dataRoot: Path.Combine(_output, "fixed-window-data", Guid.NewGuid().ToString("N")))
            { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        var fixedHandle = new WindowInteropHelper(fixedShell).EnsureHandle();
        Assert(fixedShell.ResizeMode == ResizeMode.CanMinimize && fixedShell.FindName("MaximizeButton") is null,
            "Normal launcher allows minimization without maximize or resize controls");
        Assert(fixedShell.MinWidth == fixedShell.MaxWidth && fixedShell.Width == fixedShell.MaxWidth
            && fixedShell.MinHeight == fixedShell.MaxHeight && fixedShell.Height == fixedShell.MaxHeight,
            "Normal launcher locks both dimensions to the size chosen at startup");
        var windowStyle = GetWindowLong(fixedHandle, -16);
        Assert((windowStyle & 0x10000) == 0 && (windowStyle & 0x40000) == 0 && (windowStyle & 0x20000) != 0,
            "Native window style removes maximize and thick resize frames while preserving minimize");
        Assert(System.Windows.Shell.WindowChrome.GetWindowChrome(fixedShell).ResizeBorderThickness == new Thickness(0),
            "Custom title bar exposes no resizing hit areas");
        SendMessage(fixedHandle, 0x0112, new IntPtr(0xF030), IntPtr.Zero);
        SendMessage(fixedHandle, 0x00A3, new IntPtr(2), IntPtr.Zero);
        await Idle();
        Assert(fixedShell.WindowState == WindowState.Normal, "Native maximize command and title-bar double click cannot maximize the launcher");
        fixedShell.Close();
        var preview = new MainWindow(previewMode: true, dataRoot: Path.Combine(_output, "fixture-data", Guid.NewGuid().ToString("N"))) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        preview.Show();
        preview.Width = 1000; preview.Height = 620;
        await Idle();
        preview.SetAuditState("", playerName: "");
        var play = Get<Button>(preview, "PrimaryButton");
        AuditGoldContrast(preview);
        var openedLinks = new List<Uri>();
        preview.OpenExternalLink = openedLinks.Add;
        foreach (var (name, address) in new[] { ("WebsiteLink", "https://destinydynasty.site/"), ("DiscordLink", "https://dsc.gg/destiny-dynasty-mc"), ("YouTubeLink", "https://www.youtube.com/@destiny_dynasty"), ("XLink", "https://x.com/DestinyDynasty_"), ("TatnikHostLink", "https://tatnikhost.net/l/crC7CrzY") })
        {
            var button = Get<Button>(preview, name);
            Assert(button.IsVisible && button.Focusable && button.ToolTip is string && button.MinHeight >= 36, $"{name} is visible, keyboard accessible and labelled");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert(openedLinks[^1].AbsoluteUri == address && Get<Grid>(preview, "HomeView").IsVisible,
                $"{name} opens the exact HTTPS address without changing the launcher page");
        }
        var news = Get<NewsCarousel>(preview, "News");
        Assert(news.SlideCount == 3, "Three bundled announcements appear before any network request");
        news.SetSlides(NewsFeedService.BundledNews().Take(2).ToArray()); // Two-slide fixture exercises wrap-around.
        Assert(((Border)news.FindName("CaptionSurface")).Opacity == 0, "News is image-only until hover or keyboard focus");
        Assert(news.FindName("PauseButton") is null, "Carousel has no redundant pause button");
        var nextNews = (Button)news.FindName("NextButton");
        var previousNews = (Button)news.FindName("PreviousButton");
        var incomingNews = (Image)news.FindName("CurrentImage");
        var outgoingNews = (Image)news.FindName("PreviousImage");
        nextNews.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(80);
        if (SystemParameters.ClientAreaAnimation)
        {
            var incomingX = ((TranslateTransform)incomingNews.RenderTransform).X;
            var outgoingX = ((TranslateTransform)outgoingNews.RenderTransform).X;
            Assert(incomingX > 0 && incomingX < news.ActualWidth && outgoingX < 0, "Forward news enters from the right while the old image leaves to the left");
            Assert(Math.Abs(incomingX - outgoingX - news.ActualWidth) < 1.5 && incomingNews.Opacity == 1 && outgoingNews.Opacity == 1,
                "Full-width opaque images remain adjacent throughout the swipe without a fade or empty gap");
            Capture(preview, "news-swipe-forward");
        }
        await NewsSettled(news);
        Assert(news.CurrentIndex == 1, "Manual navigation advances the news image");
        Capture(preview, "news-second-sample");
        nextNews.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await NewsSettled(news);
        Assert(news.CurrentIndex == 0, "News navigation wraps around");
        previousNews.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Task.Delay(80);
        if (SystemParameters.ClientAreaAnimation)
        {
            Assert(((TranslateTransform)incomingNews.RenderTransform).X < 0 && ((TranslateTransform)outgoingNews.RenderTransform).X > 0,
                "Previous news enters from the left even when wrapping from the first item to the last");
            Capture(preview, "news-swipe-backward");
        }
        await NewsSettled(news);
        Assert(news.CurrentIndex == 1, "Previous news wraps in the opposite direction");
        nextNews.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        previousNews.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await NewsSettled(news);
        Assert(news.CurrentIndex == 1, "A quick reversal completes both requests without replacing an image mid-swipe");
        for (var click = 0; click < 3; click++) nextNews.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await NewsSettled(news);
        Assert(news.CurrentIndex == 0 && outgoingNews.Source is null, "Rapid repeated arrows preserve the requested final image and release the outgoing frame");
        nextNews.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var newsWidth = news.Width; news.Width = newsWidth - 10;
        await Idle();
        Assert(outgoingNews.Source is null && incomingNews.RenderTransform.Transform(new Point()).X == 0,
            "Resizing during a swipe settles to a complete image without a stale offset");
        news.Width = newsWidth;
        news.SetSlides(NewsFeedService.BundledNews());
        Assert(!news.IsPlaying, "Inactive offscreen preview does not spend time rotating images");
        news.SetSlides([]);
        Assert(news.Visibility == Visibility.Collapsed && !news.IsPlaying, "Empty editorial feed hides the carousel and stops its timer");
        news.SetSlides(NewsFeedService.BundledNews().Take(1).ToArray());
        Assert(((StackPanel)news.FindName("Indicators")).Visibility == Visibility.Collapsed && !news.IsPlaying,
            "A single news image has no misleading pagination or rotation");
        news.SetSlides(NewsFeedService.BundledNews());
        Assert(Text(preview, "PrimaryLabel") == "INSTALAR", "First run offers installation");
        Assert(Text(preview, "PackLatestVersionText") == "No disponible", "Unknown remote version has no invented fallback");
        Assert(preview.DataPaths.InstallDirectory.StartsWith(_output, StringComparison.OrdinalIgnoreCase), "Preview installation is isolated");
        Capture(preview, "home-first-run");
        Assert(!Get<RadioButton>(preview, "DestinyButton").IsVisible, "Edition selection is absent from Home");
        var filesAtFirstRun = Directory.GetFiles(preview.DataPaths.Root, "*", SearchOption.AllDirectories).Length;
        Get<Button>(preview, "PrimaryButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Idle();
        Assert(Get<Grid>(preview, "InstallationView").IsVisible, "First Install opens installation management before profile or downloads");
        Assert(Get<RadioButton>(preview, "DestinyButton").IsVisible, "Variants are available in installation management");
        Assert(Directory.GetFiles(preview.DataPaths.Root, "*", SearchOption.AllDirectories).Length == filesAtFirstRun, "Opening installation management does not write game or profile files");
        Assert(Get<Button>(preview, "InstallationNav").Tag?.ToString() == "Selected" && Get<Button>(preview, "HomeNav").Tag?.ToString() != "Selected", "Installation navigation has one active indicator");
        Capture(preview, "installation-first-run");
        Get<RadioButton>(preview, "LiteButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Idle();
        Assert(Get<TextBlock>(preview, "InstallationPathText").Text == preview.DataPaths.GameDirectory, "Installation details show the game directory shared by editions");
        Capture(preview, "installation-lite");
        Get<Button>(preview, "HomeNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        preview.SetAuditState("", playerName: "");
        await Idle();
        var roundedImage = new RenderTargetBitmap((int)preview.ActualWidth, (int)preview.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        roundedImage.Render(preview);
        byte AlphaAt(int x, int y) { var pixel = new byte[4]; roundedImage.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0); return pixel[3]; }
        Assert(AlphaAt(0, 0) == 0 && AlphaAt(roundedImage.PixelWidth - 1, roundedImage.PixelHeight - 1) == 0, "Restored window visibly cuts out both opposite corners");
        Assert(AlphaAt(40, 20) == 255, "Rounding preserves the opaque title bar content");
        Assert(AlphaAt(0, 30) == 255 && AlphaAt(roundedImage.PixelWidth - 1, 30) == 255
            && AlphaAt(30, 0) == 255 && AlphaAt(30, roundedImage.PixelHeight - 1) == 255,
            "Fading outline reveals opaque window surfaces instead of the black HWND backing");
        AssertNativeCorners(preview);
        CaptureLogoComparison(preview);
        var mark = Get<Image>(preview, "HeroMark");
        Assert(mark.Source is BitmapImage { PixelHeight: > 0 } logo
            && logo.UriSource.OriginalString.EndsWith("/Brand/destiny-dynasty.png", StringComparison.Ordinal)
            && mark.Stretch == Stretch.Uniform, "Home shows the Engaste emblem and lettering without cropping");

        preview.SetAuditState("1.4.6", Check("1.4.7", true));
        Assert(Text(preview, "PrimaryLabel") == "ACTUALIZAR", "Changed pack offers update");
        Assert(Text(preview, "PackStateText") == "Actualización disponible", "Update state is explicit");
        Assert(Text(preview, "VersionSummary").Contains("1.4.6 → 1.4.7"), "Home compares both versions when an update is pending");
        Capture(preview, "home-update");
        preview.SetAuditState("1.4.7", Check("1.4.7", false));
        Assert(Text(preview, "PrimaryLabel") == "JUGAR", "Current pack offers play");
        Assert(Text(preview, "VersionSummary").Split("1.4.7").Length == 2,
            "Home shows the installed version only once when current");
        Capture(preview, "home-ready");
        Get<Button>(preview, "PrimaryButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Get<Grid>(preview, "HomeView").IsVisible && !Get<Grid>(preview, "InstallationView").IsVisible, "Play with an installed pack does not reopen variant selection");
        preview.SetAuditState("1.4.7", Check("1.4.7", true));
        Assert(Text(preview, "PrimaryLabel") == "JUGAR", "File differences alone do not force a same-version update");
        preview.SetAuditState("1.4.7", error: "No se pudo conectar con el servidor. Revisa tu conexión y vuelve a intentarlo.");
        Assert(Text(preview, "PackStateText") == "Sin verificar", "Offline installation is never called current");
        Assert(Text(preview, "PrimaryLabel") == "JUGAR", "Local installation remains launchable during a connection failure");
        Assert(!MainWindow.AllowsLocalFallback(new HttpRequestException("", null, System.Net.HttpStatusCode.NotFound)), "404 errors keep the backend recovery policy");
        Assert(LauncherPresentation.Describe("1.4.7", null, false, "Manifest unavailable", false, false).Action == "REINTENTAR", "Unsupported local fallback offers retry instead of play");
        Assert(Get<Button>(preview, "RetryCheckButton").IsVisible, "Offline play keeps a separate check action");
        Capture(preview, "home-offline");
        preview.SetAuditState("", error: "El modpack no está disponible en el servidor. Vuelve a comprobarlo más tarde.");
        Assert(Text(preview, "PrimaryLabel") == "REINTENTAR", "Missing manifest without installation offers recovery");
        Assert(!Get<Button>(preview, "RetryCheckButton").IsVisible, "No duplicate retry action when the primary button retries the check");
        Get<Button>(preview, "PrimaryButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Get<Grid>(preview, "HomeView").IsVisible, "Retrying a manifest failure stays on the current page");
        Capture(preview, "home-connection-error");
        preview.SetAuditState("", checking: true);
        Assert(!Get<Button>(preview, "PrimaryButton").IsEnabled, "Primary action waits for manifest check");
        Capture(preview, "home-loading");
        preview.SetAuditState("0.1.0", Check("0.1.0", false, "destiny-lite"), edition: PackEdition.DestinyLite);
        Assert(Get<RadioButton>(preview, "LiteButton").IsChecked == true && Get<RadioButton>(preview, "DestinyButton").IsChecked == false, "Only one edition can be selected");
        Assert(Text(preview, "EditionText") == "Destiny Lite", "Installation summary follows the selected edition");
        Capture(preview, "home-lite");
        var filesBefore = Directory.GetFiles(preview.DataPaths.Instances, "*", SearchOption.AllDirectories).Length;
        Get<RadioButton>(preview, "DestinyButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Text(preview, "EditionText") == "Destiny", "Edition control changes the active pack");
        Assert(Directory.GetFiles(preview.DataPaths.Instances, "*", SearchOption.AllDirectories).Length == filesBefore, "Selecting an edition does not install or modify game files");

        preview.SetAuditState("1.4.6", Check("1.4.7", true));
        foreach (var (status, value, label, name) in new[] {
            ("Descargando modpack · 3145728/10485760 bytes", .544, "DESCARGANDO…", "home-downloading"),
            ("Comprobando archivos · 4/10", .172, "VERIFICANDO…", "home-verifying"),
            ("Instalando Fabric 0.19.5", .74, "INSTALANDO…", "home-installing"),
            ("Preparando Minecraft", .325, "PREPARANDO…", "home-preparing") })
        {
            preview.SetAuditProgress(status, value);
            Assert(Text(preview, "PrimaryLabel") == label, $"Action matches {status}");
            Assert(!Get<Button>(preview, "PrimaryButton").IsEnabled && !Get<RadioButton>(preview, "LiteButton").IsEnabled && !Get<Button>(preview, "ProfileButton").IsEnabled && !Get<Button>(preview, "SettingsNav").IsEnabled && !Get<Button>(preview, "InstallationNav").IsEnabled && !Get<Button>(preview, "InstallPrimaryButton").IsEnabled, "Busy operation locks conflicting actions");
            Assert(!Get<Button>(preview, "HistoryButton").IsEnabled && !Get<Grid>(preview, "InstallSummary").IsVisible,
                "Busy state suspends the history shortcut and hides stale installation status");
            Capture(preview, name);
            preview.EndAuditProgress();
        }
        Assert(LauncherPresentation.Progress("Descargando modpack · 3/10", .544) == .3, "Progress uses actual file counts");
        Assert(LauncherPresentation.Progress("Descargando modpack · 1024/2048 bytes", .544) == .5, "Download progress uses real received bytes");
        Assert(LauncherPresentation.ProgressStatus("Descargando modpack · 1048576/2097152 bytes").Contains("1 MB de 2 MB"), "Download size is readable without invented percentages");
        Assert(LauncherPresentation.Progress("Instalando Fabric", .74) is null, "Unmeasured stages do not show artificial percentages");
        Assert(LauncherPresentation.Progress("Preparando Minecraft", .325) is double p && Math.Abs(p - .5) < .001, "Minecraft byte progress is mapped to its own stage");
        Assert(LauncherPresentation.Describe("1.4.7", Check("1.4.7", false), false, null, true).Action == "REINTENTAR", "Failed operation offers retry");
        preview.SetAuditFailure(); Capture(preview, "home-operation-error");

        preview.SetAuditState("1.4.7", Check(new string('9', 64), true), playerName: "MMMMMMMMMMMMMMMM");
        foreach (var (width, height) in new[] { (1000d, 620d), (820d, 560d), (760d, 500d), (680d, 480d), (1280d, 760d) })
        {
            preview.MinWidth = 640; preview.MinHeight = 440; preview.Width = width; preview.Height = height;
            await Idle();
            AssertNativeCorners(preview);
            var button = Get<Button>(preview, "PrimaryButton"); button.BringIntoView(); await Idle();
            HorizontalBounds(preview, button, $"Primary action at {width}x{height}");
            var primaryBounds = button.TransformToAncestor(preview).TransformBounds(new Rect(button.RenderSize));
            var summary = Get<Grid>(preview, "InstallSummary");
            var summaryBounds = summary.TransformToAncestor(preview).TransformBounds(new Rect(summary.RenderSize));
            Assert(Math.Abs(summaryBounds.Left + summaryBounds.Width / 2 - primaryBounds.Left - primaryBounds.Width / 2) <= 1
                && summaryBounds.Width <= primaryBounds.Width + 1 && summaryBounds.Top >= primaryBounds.Bottom,
                $"Status and version are centered under the primary action at {width}x{height}");
            var noticeTop = Get<Border>(preview, "StatusFooter").Visibility == Visibility.Visible
                ? Get<TextBlock>(preview, "StatusText").TransformToAncestor(preview).Transform(new Point(0, 0)).Y : preview.ActualHeight;
            Assert(primaryBounds.Top >= 40 && primaryBounds.Bottom < noticeTop, $"Primary action is fully visible at {width}x{height}");
            HorizontalBounds(preview, Get<Button>(preview, "ProfileButton"), $"Long profile at {width}x{height}");
            HorizontalBounds(preview, news, $"News carousel fits at {width}x{height}");
            var close = Descendants<Button>(preview).Single(control =>
                System.Windows.Automation.AutomationProperties.GetName(control) == "Cerrar");
            HorizontalBounds(preview, close, $"The close control remains in the title bar at {width}x{height}");
            var newsBounds = news.TransformToAncestor(preview).TransformBounds(new Rect(news.RenderSize));
            var logoBounds = Get<Image>(preview, "HeroMark").TransformToAncestor(preview).TransformBounds(new Rect(Get<Image>(preview, "HeroMark").RenderSize));
            var profileBounds = Get<StackPanel>(preview, "ProfilePanel").TransformToAncestor(preview).TransformBounds(new Rect(Get<StackPanel>(preview, "ProfilePanel").RenderSize));
            Assert(!newsBounds.IntersectsWith(logoBounds) && newsBounds.Top >= profileBounds.Bottom && newsBounds.Left > primaryBounds.Right,
                $"News, logo and profile do not overlap at {width}x{height}");
            Assert(logoBounds.Top >= profileBounds.Bottom && logoBounds.Bottom < primaryBounds.Top, $"Wordmark fits between navigation and launch at {width}x{height}");
            Capture(preview, $"layout-{width}x{height}");
        }
        preview.Width = 1000; preview.Height = 620; await Idle();
        Get<Button>(preview, "InstallationNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Idle();
        Capture(preview, "installation-update");
        preview.Width = 760; preview.Height = 500; await Idle();
        var installAction = Get<Button>(preview, "InstallPrimaryButton");
        HorizontalBounds(preview, installAction, "Installation action fits the minimum width");
        var installBounds = installAction.TransformToAncestor(preview).TransformBounds(new Rect(installAction.RenderSize));
        Assert(installBounds.Bottom <= preview.ActualHeight && Get<Border>(preview, "StatusFooter").Visibility == Visibility.Collapsed,
            "Installation action fits without a redundant idle footer");
        Capture(preview, "installation-compact");
        Get<Button>(preview, "HomeNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        preview.Width = 1000; preview.Height = 620; await Idle();
        preview.SetAuditState("1.4.7", Check("1.4.7", false), playerName: "Player_Destiny16");
        foreach (var scale in new[] { 1d, 1.25, 1.5, 2 }) Capture(preview, $"dpi-{scale * 100:0}", scale);
        Assert(Get<Image>(preview, "PlayerHead").Stretch == Stretch.Uniform, "Head image preserves its aspect ratio");
        Assert(Get<TextBlock>(preview, "PlayerInitial").IsVisible, "Missing skin keeps the initial fallback");

        Get<Button>(preview, "SettingsNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Idle();
        Assert(!news.IsPlaying, "Hidden Home page stops carousel playback");
        Capture(preview, "settings");
        var settings = (SettingsPage)Get<ContentControl>(preview, "SettingsPageHost").Content;
        RadioButton Section(string id) => Descendants<RadioButton>(settings).Single(r =>
            System.Windows.Automation.AutomationProperties.GetAutomationId(r) == id);
        Assert(Section("GameSection").IsChecked == true, "Settings opens on gameplay");
        Section("AccountsSection").IsChecked = true;
        await Idle();
        Capture(preview, "settings-accounts");
        Section("PerformanceSection").IsChecked = true;
        await Idle();
        Capture(preview, "settings-performance");
        var fields = Descendants<TextBox>(settings).ToArray();
        var pathInput = fields.Single(x => System.Windows.Automation.AutomationProperties.GetAutomationId(x) == "InstallDirectoryInput");
        var ramInput = fields.Single(x => System.Windows.Automation.AutomationProperties.GetAutomationId(x) == "RamInput");
        pathInput.Text = "relative-path";
        var save = Descendants<Button>(settings).Single(b => Equals(b.Content, "Guardar ajustes"));
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Descendants<TextBlock>(settings).Any(t => t.Text.Contains("Elige una ruta completa") && t.IsVisible), "Invalid install path has an inline message");
        await Idle();
        Assert(pathInput.IsVisible && !ramInput.IsVisible, "Invalid path selects the gameplay section");
        Capture(preview, "settings-path-validation");
        pathInput.Text = LauncherPaths.InstallationBaseDirectory(preview.DataPaths.Instances);
        ramInput.Text = "0"; save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Descendants<TextBlock>(settings).Any(t => t.Text.Contains("RAM válida") && t.IsVisible), "Invalid memory has an inline message");
        await Idle();
        Assert(ramInput.IsVisible && !pathInput.IsVisible, "Invalid RAM selects the performance section");
        Capture(preview, "settings-memory-validation");
        var safeRam = Math.Min(12, MemoryPolicy.System.MaximumGb);
        if (safeRam == MemoryPolicy.System.DefaultGb) safeRam = Math.Max(1, safeRam - 1);
        ramInput.Text = (MemoryPolicy.System.MaximumGb + 1).ToString();
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Descendants<TextBlock>(settings).Any(t => t.Text == MemoryPolicy.System.Warning && t.IsVisible), "Excess RAM displays the system-specific warning");
        var slider = Descendants<Slider>(settings).Single();
        Assert(slider.Maximum == MemoryPolicy.System.MaximumGb, "Slider reaches physical system RAM");
        Capture(preview, "settings-memory-limit");
        ramInput.Text = safeRam.ToString();
        Assert(settings.HasChanges, "Unsaved edits are tracked");
        LauncherConfig? saved = null;
        settings.SaveRequested = c => { saved = c; settings.MarkSaved(); return Task.CompletedTask; };
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(saved?.RamGb == safeRam && saved.InstallDirectory == preview.DataPaths.Instances, "Valid settings are submitted to the real save contract");
        Assert(!settings.HasChanges, "Saved edits do not trigger a discard prompt");
        var store = new ConfigService(preview.DataPaths); store.Save(saved!);
        Assert(store.Load().RamGb == safeRam && store.Load().PlayerName == "Player_Destiny16", "Offline profile and settings round-trip through JSON");
        preview.Width = 760; preview.Height = 500; await Idle(); Capture(preview, "settings-compact");
        foreach (var control in Descendants<Button>(settings).Where(x => x.IsVisible)) HorizontalBounds(preview, control, "Settings action at minimum size");
        if (_remoteSkin)
        {
            Get<Button>(preview, "HomeNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            preview.Width = 1000; preview.Height = 620; await Idle();
            preview.SetAuditState("1.4.7", Check("1.4.7", false), playerName: "Notch");
            using var heads = new PlayerHeadService(preview.DataPaths);
            BitmapImage? head = null;
            try { head = await heads.GetHeadAsync("Notch", CancellationToken.None); }
            catch (Exception ex) { Skipped.Add($"Remote skin unavailable: {ex.GetType().Name}"); }
            if (head is not null)
            {
                Assert(head.IsFrozen && head.PixelWidth > 0 && head.PixelHeight > 0, "External head service produces a usable image");
                Get<Image>(preview, "PlayerHead").Source = head; Get<Image>(preview, "PlayerHead").Visibility = Visibility.Visible;
                Get<TextBlock>(preview, "PlayerInitial").Visibility = Visibility.Collapsed;
                Assert(Directory.GetFiles(Path.Combine(preview.DataPaths.Cache, "player-heads")).Length > 0, "Head cache stays inside isolated test data");
                Capture(preview, "home-remote-skin");
            }
        }
        Get<Button>(preview, "HomeNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        preview.Width = 680; preview.Height = 480; await Idle();
        var settingsBounds = Get<Button>(preview, "SettingsNav").TransformToAncestor(preview).TransformBounds(new Rect(Get<Button>(preview, "SettingsNav").RenderSize));
        var socialBounds = Get<StackPanel>(preview, "SocialLinks").TransformToAncestor(preview).TransformBounds(new Rect(Get<StackPanel>(preview, "SocialLinks").RenderSize));
        Assert(socialBounds.Top >= settingsBounds.Bottom && socialBounds.Bottom <= preview.ActualHeight, "Social links fit below navigation at the smallest audited height");
        preview.SetAuditState("1.4.7", Check("1.4.7", false));
        var repairMenu = Get<Button>(preview, "GameOptionsButton").ContextMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Reparar modpack"));
        var installedBeforeDialog = Directory.GetFiles(preview.DataPaths.Instances, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);
        var closeRepair = preview.Dispatcher.BeginInvoke(new Action(async () =>
        {
            var dialog = Application.Current.Windows.OfType<RepairDialog>().Single(w => w.IsVisible);
            Assert(dialog.Owner == preview && dialog.Prompt.RemoveThirdPartyMods.IsChecked == false, "Real repair modal belongs to the launcher and cleanup starts unchecked");
            await Task.Delay(300);
            Capture(dialog, "repair-dialog");
            Descendants<Button>(dialog).Single(b => Equals(b.Content, "Cancelar")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }));
        repairMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await closeRepair;
        Assert(!Application.Current.Windows.OfType<RepairDialog>().Any(w => w.IsVisible) && installedBeforeDialog.All(f => File.ReadAllBytes(f.Key).SequenceEqual(f.Value)),
            "Cancel closes the real modal without changing any installed files");
        preview.Close();

        var profile = new ProfileDialog("MMMMMMMMMMMMMMMM") { ShowActivated = false, Left = -32000, Top = -32000, WindowStartupLocation = WindowStartupLocation.Manual };
        profile.Show(); await Idle(); Capture(profile, "profile");
        var nameInput = Descendants<TextBox>(profile).Single();
        var profileSave = Descendants<Button>(profile).Single(b => Equals(b.Content, "Guardar nombre"));
        nameInput.Text = "ab";
        Assert(!profileSave.IsEnabled, "Too-short offline name cannot be saved");
        nameInput.Text = "bad name!";
        Assert(!profileSave.IsEnabled, "Invalid offline characters cannot be saved"); Capture(profile, "profile-validation");
        nameInput.Text = "Player_123";
        Assert(profileSave.IsEnabled, "Valid offline name can be saved");
        Assert(profileSave.IsDefault && Descendants<Button>(profile).Any(b => b.IsCancel), "Profile supports Enter and Escape");
        profile.Close();
        await AuditGameLifetime();
    }

    private static async Task AuditDownloadProgress()
    {
        var window = new MainWindow(previewMode: true, dataRoot: Path.Combine(_output, "isolated-data", Guid.NewGuid().ToString("N")));
        using var cancel = new CancellationTokenSource();
        window.ShowActivated = window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -32000;
        window.Show(); await Idle();
        var control = window.BeginControl(cancel);
        window.PreviewLaunchDownload();
        window.SetAuditProgress("Descargando mapa · 10485760/20971520 bytes", .5);
        var bar = Get<ProgressBar>(window, "Progress");
        var button = Get<Button>(window, "CancelDownloadButton");
        Assert(!bar.IsIndeterminate && button.Visibility == Visibility.Visible, "Download shows determinate progress and a cancel button");
        Assert(Get<TextBlock>(window, "StatusText").Text.Contains("10 MB de 20 MB"), "Download status is formatted in MB");
        var pause = Get<Button>(window, "PauseDownloadButton");
        await Idle(); Capture(window, "downloading");
        pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var gate = LaunchControl.CheckpointAsync(control, cancel.Token);
        Assert(!gate.IsCompleted && pause.Content.ToString() == "Reanudar", "Pause blocks transfers");
        await Idle(); Capture(window, "paused");
        window.Width = 760; window.Height = 500; await Idle();
        Assert(button.IsVisible && pause.IsVisible && button.TranslatePoint(new Point(button.ActualWidth, button.ActualHeight), window).X <= window.ActualWidth,
            "Pause and cancel fit the compact footer");
        Capture(window, "compact-paused");
        window.Width = 1000; window.Height = 620; await Idle();
        pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await gate.WaitAsync(TimeSpan.FromSeconds(2));
        pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var blocked = LaunchControl.CheckpointAsync(control, cancel.Token);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(cancel.IsCancellationRequested && !button.IsEnabled && blocked.IsCanceled, "Cancel wakes paused downloads");
        _ = window.Dispatcher.BeginInvoke(new Action(async () =>
        {
            await Task.Delay(490);
            var dialog = window.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
            Capture(dialog, "cleanup");
            dialog.Close();
        }));
        Assert(await control.KeepAsync(125829120), "Closing cleanup dialog preserves verified downloads");
        window.EndAuditProgress();
        await AuditStartupStop(window);
        if (Environment.GetEnvironmentVariable("DESTINY_TEST_JDK") is { } java)
            await AuditJvmStop(window, java);
        window.Close();
        await AuditTransfers();
    }

    private static Task AuditUninstall()
    {
        var paths = new LauncherPaths(Path.Combine(_output, "isolated-uninstall-data")); paths.Ensure();
        File.WriteAllText(paths.ConfigFile, "test profile - keep");
        var data = new InstallationDataService(paths);
        var instance = Path.Combine(paths.Root, "instances", "DestinyDynasty-con-una-ruta-larga-para-comprobar-el-ajuste-del-texto");
        Directory.CreateDirectory(instance);
        File.WriteAllText(Path.Combine(instance, "destiny-installed.json"), "{\"Version\":\"1.4.7\"}");
        File.WriteAllText(Path.Combine(instance, "world.fixture"), "keep"); data.Register(instance);
        var dialog = new UninstallDialog(data);
        var root = (FrameworkElement)dialog.Content; dialog.Content = null;
        System.Windows.Documents.TextElement.SetForeground(root, (Brush)Application.Current.FindResource("Ink"));
        var profiles = Get<CheckBox>(dialog, "ProfilesOption"); var games = Get<CheckBox>(dialog, "GamesOption");
        Assert(profiles.IsChecked != true && games.IsChecked != true, "Uninstall preserves all player data by default");
        void Render(string name, double scale, double width = 780, double height = 504)
        {
            root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
            foreach (var visual in Descendants<UIElement>(root)) visual.InvalidateVisual();
            root.InvalidateVisual(); root.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); bitmap.Render(root);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(_output, name + ".png"))) encoder.Save(file);
            var action = Get<Button>(dialog, "RemoveButton");
            var bounds = action.TransformToAncestor(root).TransformBounds(new Rect(action.RenderSize));
            Assert(bounds.Bottom <= height && bounds.Right <= width && bounds.Width >= 150 && bounds.Height >= 40, "Uninstall action remains visible: " + name);
        }
        foreach (var scale in new[] { 1d, 1.25, 1.5, 2d }) Render("uninstall-default-" + scale, scale);
        profiles.IsChecked = true;
        Assert(Get<TextBlock>(dialog, "Summary").Text.Contains("instalaciones del juego"), "Profile-only cleanup communicates that games are preserved");
        games.IsChecked = true;
        Assert(Get<Border>(dialog, "GameDetails").Visibility == Visibility.Visible && Get<TextBlock>(dialog, "GamePaths").Text.Contains(instance), "Game cleanup reveals exact owned paths before confirmation");
        Render("uninstall-game-removal", 1);
        Render("uninstall-compact", 1, 730, 440);
        var warning = Get<TextBlock>(dialog, "GameWarning");
        var warningBounds = warning.TransformToAncestor(root).TransformBounds(new Rect(warning.RenderSize));
        Assert(warning.Visibility == Visibility.Visible && warningBounds.Bottom <= 440 && warning.Text.Contains("mundos"), "World deletion warning remains visible in the compact footer");
        games.IsChecked = false; profiles.IsChecked = false;
        Assert(Get<Border>(dialog, "GameDetails").Visibility == Visibility.Collapsed, "Deselection hides destructive game warning");
        Assert(File.ReadAllText(paths.ConfigFile) == "test profile - keep" && File.Exists(Path.Combine(instance, "world.fixture")), "Selection and rendering never delete player files");
        Assert(!dialog.IsVisible && PresentationSource.FromVisual(root) is null, "Uninstaller preview does not open a window or capture desktop input");
        dialog.Close();
        var farewell = new FarewellWindow();
        var farewellRoot = (FrameworkElement)farewell.Content; farewell.Content = null;
        farewellRoot.Measure(new Size(600, 390)); farewellRoot.Arrange(new Rect(0, 0, 600, 390)); farewellRoot.UpdateLayout();
        var image = new RenderTargetBitmap(600, 390, 96, 96, PixelFormats.Pbgra32); image.Render(farewellRoot);
        var farewellEncoder = new PngBitmapEncoder(); farewellEncoder.Frames.Add(BitmapFrame.Create(image));
        using (var file = File.Create(Path.Combine(_output, "uninstall-farewell.png"))) farewellEncoder.Save(file);
        Assert(Descendants<TextBlock>(farewellRoot).Any(t => t.Text == "Hasta pronto"), "Farewell includes the goodbye message");
        Assert(Descendants<Button>(farewellRoot).Any(b => Equals(b.Content, "CERRAR") && b.IsDefault), "Farewell has an accessible close action");
        farewell.Close();
        return Task.CompletedTask;
    }

    private static void AuditGoldContrast(MainWindow window)
    {
        var letters = (LinearGradientBrush)Application.Current.FindResource("GoldLetter");
        var panel = ((SolidColorBrush)Application.Current.FindResource("Panel")).Color;
        Assert(letters.GradientStops.All(stop => Contrast(stop.Color, panel) >= 4.5),
            "Small gold lettering stays readable across the highlight");

        // Sample the actual layers behind the caption, excluding the dark bevel outside it.
        var button = Get<Button>(window, "PrimaryButton");
        var label = Get<TextBlock>(window, "PrimaryLabel");
        var ink = ((SolidColorBrush)label.Foreground).Color;
        var bounds = label.TransformToAncestor(button).TransformBounds(new Rect(label.RenderSize));
        var image = new RenderTargetBitmap((int)button.ActualWidth, (int)button.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var content = (UIElement)button.Content;
        var opacity = content.Opacity;
        try { content.Opacity = 0; image.Render(button); }
        finally { content.Opacity = opacity; }
        var area = new Int32Rect((int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height);
        var pixels = new int[area.Width * area.Height];
        image.CopyPixels(area, pixels, area.Width * 4, 0);
        Assert(pixels.Length > 0 && pixels.All(p => Contrast(ink, Color.FromRgb((byte)(p >> 16), (byte)(p >> 8), (byte)p)) >= 4.5),
            "Primary button caption has readable contrast across the rendered gold background");
    }

    private static async Task AuditHeadless()
    {
        // No Show, Activate, native handle creation, input injection, or game-session watcher.
        // The WPF content is detached and laid out only in memory while the user is playing.
        var window = new MainWindow(previewMode: true, dataRoot: Path.Combine(_output, "isolated-data", Guid.NewGuid().ToString("N")));
        var root = (FrameworkElement)window.Content;
        window.Content = null;
        System.Windows.Documents.TextElement.SetForeground(root, (Brush)Application.Current.FindResource("Ink"));
        void Layout(double width = 1000, double height = 620)
        {
            window.MinWidth = 640; window.MinHeight = 440;
            window.Width = width; window.Height = height;
            root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
        }
        void CaptureContent(string name)
        {
            var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(_output, name + ".png")); encoder.Save(file);
        }
        Layout();
        Assert(!window.IsVisible && PresentationSource.FromVisual(root) is null, "Headless checks create no visible window or presentation source");
        Assert(window.FindName("ActionHint") is null, "Primary button has no redundant hint");
        Assert(Get<TextBlock>(window, "LauncherVersionText").Opacity == .7, "Launcher version has subdued opacity");
        foreach (var name in new[] { "HomeNav", "InstallationNav", "SettingsNav" })
        {
            var path = Descendants<System.Windows.Shapes.Path>(Get<Button>(window, name)).Single();
            Assert(path.Fill is not null && path.Stroke is null && !path.Data.Bounds.IsEmpty, $"{name} uses a filled vector icon in the launcher palette");
        }
        var footer = Get<Border>(window, "StatusFooter");
        foreach (var installed in new[] { "", "1.4.7" })
        {
            window.SetAuditState(installed, Check("1.4.7", false)); Layout();
            Assert(footer.Visibility == Visibility.Collapsed, $"Idle state '{installed}' has no bottom microcopy");
        }
        var avatar = Get<Border>(window, "ProfileAvatar");
        var headerProfile = Get<Button>(window, "ProfileButton");
        window.SetAuditState("", playerName: ""); Layout();
        Assert(avatar.Visibility == Visibility.Collapsed && Get<TextBlock>(window, "PlayerInitial").Text == "" &&
            Get<TextBlock>(window, "PlayerNameText").TranslatePoint(new Point(), headerProfile).X < 20, "Empty profile reserves no avatar space");
        CaptureContent("home-no-player");
        window.SetAuditState("1.4.7", Check("1.4.7", false)); Layout();
        Assert(avatar.Visibility == Visibility.Visible && avatar.ActualWidth == 36, "Named profile restores the portrait");
        var serverLabel = Get<TextBlock>(window, "ServerLabel");
        const string host = "play.example.org";
        (string name, ServerStatus state)[] states =
        [
            ("consultando", ServerStatus.Checking), ("online", ServerStatus.Online(host, 32, 100, 48)),
            ("offline", ServerStatus.Offline(host)), ("solo-online", ServerStatus.Online(host, null, null, 48)),
            ("mantenimiento", ServerStatus.Maintenance(host)),
            ("sin-verificar", ServerStatus.Unknown)
        ];
        void SetServer(ServerStatus state)
        {
            window.ShowServerStatus(state);
            Layout();
        }
        int[] GemPixels(int frameIndex)
        {
            window.SetGemFrame(frameIndex);
            Layout();
            var badge = Get<Border>(window, "ServerBadge");
            var pos = badge.TranslatePoint(new Point(), root);
            var image = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(root);
            var area = new Int32Rect((int)pos.X, (int)pos.Y, (int)badge.ActualWidth, (int)badge.ActualHeight);
            var pixels = new int[area.Width * area.Height];
            image.CopyPixels(area, pixels, area.Width * 4, 0);
            return pixels;
        }
        SetServer(ServerStatus.Online(host, 32, 100, 48));
        var firstGem = GemPixels(0);
        Assert(!firstGem.SequenceEqual(GemPixels(30)), "The online gem turns at native size");
        Assert(firstGem.SequenceEqual(GemPixels(ServerGemClock.FrameCount)), "The gem loop returns to its initial frame");
        SetServer(ServerStatus.Offline(host));
        Assert(GemPixels(0).SequenceEqual(GemPixels(30)), "Offline stays still after an online session");
        window.SetGemFrame(0);
        var gallery = new DrawingVisual();
        using (var drawing = gallery.RenderOpen())
        {
            for (var i = 0; i < states.Length; i++)
            {
                var (name, state) = states[i];
                SetServer(state);
                Assert(serverLabel.Text == state.State && !serverLabel.Text.Contains(" ms") &&
                    Get<StackPanel>(window, "PlayerMetric").Visibility == (state.Players is null ? Visibility.Collapsed : Visibility.Visible) &&
                    Get<TextBlock>(window, "ServerPlayers").Text == (state.Players ?? ""), $"Server status and players only: {name}");
                Assert((Get<Canvas>(window, "SpinningGem").Visibility == Visibility.Visible) == state.IsOnline &&
                    (Get<Grid>(window, "StaticGem").Visibility == Visibility.Visible) != state.IsOnline,
                    $"Only an online server uses the animated gem: {name}");
                var indicator = Get<Border>(window, "ServerBadge");
                var bounds = indicator.TransformToAncestor(root).TransformBounds(new Rect(indicator.RenderSize));
                Assert(bounds.Width < 310 && bounds.Right <= 1000, $"Server badge fits: {name}");
                var frame = new RenderTargetBitmap(2000, 1240, 192, 192, PixelFormats.Pbgra32);
                frame.Render(root);
                var region = new CroppedBitmap(frame, new Int32Rect(1320, (int)Math.Round(bounds.Top + bounds.Bottom) - 70, 660, 140));
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(region));
                using var file = File.Create(Path.Combine(_output, $"server-{name}.png"));
                encoder.Save(file);
                drawing.DrawImage(region, new Rect(i % 2 * 668, i / 2 * 148, 660, 140));
            }
        }
        var sheet = new RenderTargetBitmap(1328, 436, 96, 96, PixelFormats.Pbgra32);
        sheet.Render(gallery);
        var galleryEncoder = new PngBitmapEncoder();
        galleryEncoder.Frames.Add(BitmapFrame.Create(sheet));
        using (var output = File.Create(Path.Combine(_output, "server-states.png"))) galleryEncoder.Save(output);
        SetServer(states[1].state);
        Layout();
        AuditGoldContrast(window);
        CaptureContent("home");
        foreach (var size in new[] { (760, 500), (1000, 620) })
        {
            Layout(size.Item1, size.Item2);
            var badge = Get<Border>(window, "ServerBadge");
            var newsPanel = Get<NewsCarousel>(window, "News");
            var badgeBounds = badge.TransformToAncestor(root).TransformBounds(new Rect(badge.RenderSize));
            var newsBounds = newsPanel.TransformToAncestor(root).TransformBounds(new Rect(newsPanel.RenderSize));
            Assert(badgeBounds.Right <= size.Item1 && badgeBounds.Bottom < newsBounds.Top && serverLabel.ActualWidth > 0 && Get<TextBlock>(window, "ServerPlayers").ActualWidth > 0,
                $"Server status fits above news at {size.Item1}x{size.Item2}");
        }
        if (_newsArtwork)
        {
            var news = Get<NewsCarousel>(window, "News");
            news.Visibility = Visibility.Collapsed;
            Layout(); CaptureContent("launcher-no-news");
            news.Visibility = Visibility.Visible;
            for (var slide = 0; slide < news.SlideCount; slide++)
            {
                ((RadioButton)((StackPanel)news.FindName("Indicators")).Children[slide]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                news.SuspendPlayback(true);
                Layout(); CaptureContent($"news-{slide + 1}-home");
            }
            news.SetSlides([]); news.SetSlides(NewsFeedService.BundledNews());
            news.SuspendPlayback(false);
        }
        var gameOptions = Get<Button>(window, "GameOptionsButton");
        var gameMenu = gameOptions.ContextMenu;
        var gameItems = gameMenu.Items.OfType<MenuItem>().ToArray();
        Assert(gameItems.Select(i => i.Header?.ToString()).SequenceEqual(new[] { "Ajustes del juego", "Crear acceso directo en el escritorio", "Ver capturas", "Buscar actualizaciones", "Reparar modpack", "Abrir configuración de este perfil", "Tiempo de juego e historial" }),
            "Game menu includes settings, shortcut, screenshots, manual update check and repair");
        gameMenu.Measure(new Size(300, 340)); gameMenu.Arrange(new Rect(0, 0, 300, gameMenu.DesiredSize.Height)); gameMenu.UpdateLayout();
        var gameBitmap = new RenderTargetBitmap(300, (int)Math.Ceiling(gameMenu.ActualHeight), 96, 96, PixelFormats.Pbgra32); gameBitmap.Render(gameMenu);
        var gameEncoder = new PngBitmapEncoder(); gameEncoder.Frames.Add(BitmapFrame.Create(gameBitmap));
        using (var file = File.Create(Path.Combine(_output, "game-menu.png"))) gameEncoder.Save(file);
        gameItems[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert(Get<ContentControl>(window, "SettingsPageHost").Visibility == Visibility.Visible, "Game settings menu opens the existing configuration view");
        Get<Button>(window, "HomeNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        PackEdition? shortcutEdition = null; window.CreateDesktopShortcut = edition => { shortcutEdition = edition; return "fixture.lnk"; };
        gameItems[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert(Get<TextBlock>(window, "Confirmation").Visibility == Visibility.Visible
            && Text(window, "Confirmation") == "Acceso directo creado", "Shortcut creation gives immediate feedback on Home");
        Assert(shortcutEdition == PackEdition.Destiny, "Shortcut action selects the current pack without creating a desktop file during UI tests");
        var screenshotFolders = new List<string>(); window.OpenDirectory = screenshotFolders.Add;
        gameItems[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert(screenshotFolders.Single() == Path.Combine(window.DataPaths.GameDirectory, "screenshots") && Directory.Exists(screenshotFolders.Single()),
            "Screenshots opens the shared game's screenshots directory using the injected Explorer action");
        window.SetAuditProgress("Comprobando archivos · 1/2", .2);
        Assert(!gameOptions.IsEnabled, "Busy game operations disable the contextual menu"); window.EndAuditProgress();
        window.SetAuditState("", edition: PackEdition.DestinyLite);
        Assert(!Get<Button>(window, "GameOptionsButton").ContextMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Reparar modpack")).IsEnabled,
            "Repair stays disabled when the selected edition has no instance directory");
        window.SetAuditState("1.4.7", Check("1.4.7", false)); Layout();
        window.SetAuditState("1.4.7", Check("1.4.7", true));
        Assert(Text(window, "PrimaryLabel") == "JUGAR", "A same-version modpack stays playable despite local file differences");
        Point PlayPosition() => Get<Button>(window, "PrimaryButton").TranslatePoint(new Point(), root);
        var beforeCheck = PlayPosition();
        window.SetAuditState("1.4.7", checking: true); Layout();
        Assert(footer.Visibility == Visibility.Collapsed && Text(window, "PrimaryLabel") == "COMPROBANDO…"
            && PlayPosition() == beforeCheck, "Home shows manifest checks without shifting the play button");
        window.SetAuditState("1.4.7", Check("1.4.7", false)); Layout();
        Assert(PlayPosition() == beforeCheck, "Finishing a manifest check keeps the play button in place");
        window.SetAuditState("1.4.7", error: "Sin conexión"); Layout();
        Assert(footer.Visibility == Visibility.Visible && Get<TextBlock>(window, "StatusDetail").Visibility == Visibility.Visible, "Connection errors retain their explanation");
        CaptureContent("connection-error");
        window.SetAuditState("1.4.7", Check("1.4.7", false));
        window.SetAuditProgress("Descargando modpack · 1024/2048 bytes", .3); Layout();
        Assert(footer.Visibility == Visibility.Visible && Get<ProgressBar>(window, "Progress").Value == .5, "Downloads retain real progress without filler text");
        Assert(Get<TextBlock>(window, "StatusDetail").Visibility == Visibility.Collapsed, "Progress does not repeat keep-open instructions");
        window.EndAuditProgress();
        window.SetAuditState("1.4.7", Check("1.4.7", false));
        Get<Button>(window, "InstallationNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Layout();
        Assert(!Descendants<TextBlock>(root).Any(t => t.Text.Contains("Seleccionar una variante no descarga") || t.Text.Contains("La variante que usarás")), "Installation omits redundant explanations");
        var openedFolders = new List<string>(); window.OpenDirectory = openedFolders.Add;
        var folderButton = Get<Button>(window, "OpenInstallationFolderButton");
        Assert(folderButton.IsEnabled, "Existing installation exposes Open folder");
        folderButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(openedFolders.Single() == window.DataPaths.GameDirectory, "Open folder targets the shared game directory without launching Explorer in the test");
        window.SetAuditState("", edition: PackEdition.DestinyLite); Layout();
        Assert(folderButton.IsEnabled, "Lite can open the existing shared game directory before its own profile is installed");
        folderButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(openedFolders.Count == 2 && openedFolders[1] == window.DataPaths.GameDirectory && !Directory.Exists(window.DataPaths.Instance("destiny-lite")), "Opening the shared folder never creates an absent Lite installation");
        window.SetAuditState("1.4.7", Check("1.4.7", false)); Layout();
        CaptureContent("installation");
        Layout(680, 480);
        var folderBounds = folderButton.TransformToAncestor(root).TransformBounds(new Rect(folderButton.RenderSize));
        Assert(folderBounds.Left >= 0 && folderBounds.Right <= root.ActualWidth, "Open folder fits the compact installation page");
        CaptureContent("installation-compact");
        Layout();
        Get<Button>(window, "SettingsNav").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Layout();
        var settings = (SettingsPage)Get<ContentControl>(window, "SettingsPageHost").Content;
        var multi = Descendants<CheckBox>(settings).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "MultiAccountToggle");
        var betaToggle = Descendants<CheckBox>(settings).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "BetaUpdatesToggle");
        Assert(betaToggle.IsChecked == false, "Beta channel requires opt-in");
        betaToggle.IsChecked = true;
        Assert(settings.HasChanges, "Channel edit is tracked");
        Layout();
        CaptureContent("beta-channel");
        var autoJoin = Descendants<CheckBox>(settings).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "AutoJoinServerToggle");
        var gameWidth = Descendants<TextBox>(settings).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "GameWidthInput");
        var gameHeight = Descendants<TextBox>(settings).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "GameHeightInput");
        var gameModes = Descendants<RadioButton>(settings).Where(c => c.GroupName == "GameWindowMode").ToArray();
        Assert(gameModes.Length == 3 && gameModes.Count(c => c.IsChecked == true) == 1 && gameWidth.IsEnabled, "Game settings expose three exclusive modes with editable windowed resolution");
        gameModes.Single(c => Equals(c.Content, "Maximizada")).IsChecked = true;
        Assert(!gameWidth.IsEnabled && !gameHeight.IsEnabled, "Maximized mode uses the desktop area instead of a conflicting custom window size");
        gameModes.Single(c => Equals(c.Content, "Ventana")).IsChecked = true;
        gameWidth.Text = "1600"; gameHeight.Text = "900";
        Assert(autoJoin.IsChecked == false, "Settings leave automatic server entry disabled by default");
        var downloadMap = Descendants<CheckBox>(settings).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "DownloadMapToggle");
        Assert(downloadMap.IsChecked == true, "Destiny downloads the world map by default");
        downloadMap.IsChecked = false;
        autoJoin.IsChecked = true;
        Assert(settings.HasChanges, "Changing automatic server entry participates in unsaved settings tracking");
        autoJoin.IsChecked = false;
        Assert(multi.IsChecked == false && Get<Button>(window, "ProfileButton").ContextMenu is null, "Multicuentas is opt-in and leaves the single-profile control unchanged");
        var baseInput = Descendants<TextBox>(settings).Single(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "InstallDirectoryInput");
        var javaInput = Descendants<TextBox>(settings).Single(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "JavaArgumentsInput");
        var fixedFolder = Descendants<TextBlock>(settings).Single(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "FixedInstallationFolder");
        Assert(baseInput.Text == LauncherPaths.InstallationBaseDirectory(window.DataPaths.Instances) && fixedFolder.Text == "\\Destiny",
            "Only the installation parent is editable; the existing final folder is fixed");
        Assert(javaInput.Text == LauncherConfig.DefaultJavaArguments, "Java arguments start with the launcher defaults");
        Assert(!Descendants<TextBlock>(settings).Any(t => t.Text.Contains("carpeta hermana") || t.Text.Contains("Prepara el launcher")), "Settings keep labels and validation without filler paragraphs");
        Descendants<RadioButton>(settings).Single(r => System.Windows.Automation.AutomationProperties.GetAutomationId(r) == "PerformanceSection").IsChecked = true;
        Layout();
        var slider = Descendants<Slider>(settings).Single();
        var ram = Descendants<TextBox>(settings).Single(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "RamInput");
        Assert(slider.Minimum == 1 && slider.Maximum == MemoryPolicy.System.MaximumGb && slider.SmallChange == 1 && slider.LargeChange == 2, "RAM slider retains one-GB precision and two-GB major steps");
        Assert(Descendants<RamTickBar>(slider).Count() == 1 && slider.Height == 40, "RAM rail has integrated divisions without an extra scale row");
        var track = (Track)slider.Template.FindName("PART_Track", slider);
        var ticks = Descendants<RamTickBar>(slider).Single();
        Assert(Math.Abs(ticks.ActualWidth - (track.ActualWidth - track.Thumb.ActualWidth)) < .1, "RAM divisions align exactly with the thumb center range");
        var quickValue = Math.Max(1, Math.Min(10, MemoryPolicy.System.MaximumGb - 1));
        slider.Value = quickValue;
        Assert(ram.Text == quickValue.ToString(), "RAM slider updates the numeric badge");
        Slider.IncreaseSmall.Execute(null, slider);
        var nextValue = Math.Min(quickValue + 1, MemoryPolicy.System.MaximumGb);
        Assert(slider.Value == nextValue && ram.Text == nextValue.ToString(), "Standard slider commands move RAM by one GB without physical keyboard input");
        var oddValue = Math.Min(7, MemoryPolicy.System.MaximumGb);
        if (oddValue % 2 == 0) oddValue--;
        ram.Text = oddValue.ToString();
        Assert(slider.Value == oddValue, "Odd RAM values remain supported");
        ram.Text = "32";
        Assert(ram.Text == "32" && slider.Value == Math.Min(32, MemoryPolicy.System.MaximumGb), "Manual RAM entry remains visible while the slider stays within the safe cap");
        LauncherConfig? saved = null;
        settings.SaveRequested = c => { saved = c; settings.MarkSaved(); return Task.CompletedTask; };
        var save = Descendants<Button>(settings).Single(b => Equals(b.Content, "Guardar ajustes"));
        ram.Text = "0";
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(saved is null && Descendants<TextBlock>(settings).Any(t => t.Text.Contains("RAM válida")), "RAM validation remains available after removing help paragraphs");
        var warning = Descendants<Border>(settings).Single(b => b.Child is StackPanel panel &&
            panel.Children.OfType<TextBlock>().Any(t => t.Text == MemoryPolicy.HighAllocationTitle));
        slider.Value = slider.Maximum;
        Layout();
        Assert(warning.Visibility == Visibility.Visible, "High RAM displays the warning via slider");
        CaptureContent("settings-ram-warning");
        ram.Text = MemoryPolicy.System.DefaultGb.ToString();
        Assert(warning.Visibility == Visibility.Collapsed, "Lowering RAM hides the warning");
        var safeSavedRam = MemoryPolicy.System.MaximumGb;
        ram.Text = safeSavedRam.ToString();
        Assert(warning.Visibility == Visibility.Visible, "Manual high RAM displays the warning");
        javaInput.Text = "-Ddestiny.test=custom";
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(saved?.BetaUpdates == true && saved.RamGb == safeSavedRam && saved.JavaArguments == "-Ddestiny.test=custom" && saved.InstallDirectory == window.DataPaths.Instances,
            "Saving JVM flags and RAM preserves the existing full installation path");
        javaInput.Text = "-Dtest=\"unfinished";
        saved = null;
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(saved is null && Descendants<TextBlock>(settings).Any(t => t.Text.Contains("comillas")), "Invalid JVM quoting is reported without saving");
        Descendants<Button>(settings).Single(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "ResetJavaArguments")
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(javaInput.Text == LauncherConfig.DefaultJavaArguments, "Restore defaults replaces only the Java arguments field");
        var newBase = Path.Combine(_output, "new base");
        baseInput.Text = newBase;
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(saved?.InstallDirectory == Path.Combine(newBase, "Destiny") && !Directory.Exists(newBase),
            "Changing the base preserves the fixed name without moving or creating files");
        baseInput.Text = LauncherPaths.InstallationBaseDirectory(window.DataPaths.Instances);
        multi.IsChecked = true;
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(saved?.MultiAccountEnabled == true && saved.PlayerName == "Player_Destiny16" && !saved.AutoJoinServer,
            "Settings save multicuentas and disabled server entry without changing the active offline name");
        Assert(saved?.GameWidth == 1600 && saved.GameHeight == 900 && saved.WindowMode == GameWindowMode.Windowed, "Resolution is saved alongside server entry and existing player settings");
        Assert(saved?.DownloadsMap(PackEdition.Destiny) == false && saved.DownloadsMap(PackEdition.DestinyStaff) && !saved.DownloadsMap(PackEdition.DestinyLite)
            && saved.DownloadMapPackages.Count == 1, "Saving keeps the world map choice of this edition only; the others keep their defaults");
        var liteMapSettings = new SettingsPage(new LauncherConfig { SelectedEdition = PackEdition.DestinyLite });
        liteMapSettings.Measure(new Size(900, 700)); liteMapSettings.Arrange(new Rect(0, 0, 900, 700)); liteMapSettings.UpdateLayout();
        Assert(Descendants<CheckBox>(liteMapSettings).Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "DownloadMapToggle").IsChecked == false,
            "Lite does not download the world map by default");
        gameWidth.Text = "0"; saved = null; save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(saved is null && Descendants<TextBlock>(settings).Any(t => t.Text.Contains("640 y 7680")), "Invalid game width is rejected before settings can be saved");
        gameWidth.Text = "1600";
        // Keep both clickable track segments visible for the width checks below.
        slider.Value = Math.Max(1, slider.Maximum - 1);
        Layout(); CaptureContent("settings");
        foreach (var (width, height) in new[] { (820d, 560d), (760d, 500d), (680d, 480d) })
        {
            // A detached tree has no IsVisible flag. Layout each section before measuring
            // its controls, since WPF retains the previous bounds of collapsed children.
            foreach (var section in Descendants<RadioButton>(settings).Where(r => r.GroupName == "SettingsSection").ToArray())
            {
                section.IsChecked = true;
                Layout(width, height);
                foreach (var control in Descendants<ButtonBase>(settings))
                {
                    if (!IsDisplayed(control)) continue;
                    var bounds = control.TransformToAncestor(root).TransformBounds(new Rect(control.RenderSize));
                    Assert(bounds.Left >= 0 && bounds.Right <= width && bounds.Width > 0,
                        $"Settings control fits {section.Content} at {width}x{height} ({control.Content}, {bounds})");
                }
                var id = System.Windows.Automation.AutomationProperties.GetAutomationId(section);
                CaptureContent(id == "GameSection" ? $"settings-{width}x{height}" : $"settings-{id}-{width}x{height}");
            }
        }
        static bool IsDisplayed(DependencyObject control)
        {
            for (var current = control; current is not null; current = VisualTreeHelper.GetParent(current))
                if (current is UIElement { Visibility: not Visibility.Visible }) return false;
            return true;
        }
        Assert(!window.IsVisible && PresentationSource.FromVisual(root) is null, "Headless checks finish without opening or activating any window");
        var liteSettings = new SettingsPage(new LauncherConfig { InstallDirectory = window.DataPaths.Instances, SelectedEdition = PackEdition.DestinyLite });
        liteSettings.Measure(new Size(800, 540)); liteSettings.Arrange(new Rect(0, 0, 800, 540)); liteSettings.UpdateLayout();
        Assert(Descendants<TextBlock>(liteSettings).Any(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "FixedInstallationFolder" && t.Text == "\\Destiny-Lite"),
            "Lite displays its fixed sibling folder while sharing the same editable base");
        window.SetAuditAccounts(true, ["First_Player", "Second_Player"], "First_Player");
        var profileButton = Get<Button>(window, "ProfileButton");
        Assert(profileButton.ContextMenu.Items.OfType<MenuItem>().Count() == 3 && profileButton.ContextMenu.Items.OfType<MenuItem>().Count(m => m.IsChecked) == 1,
            "Account dropdown contains saved names, exactly one selection and Manage accounts");
        var menu = profileButton.ContextMenu;
        menu.Measure(new Size(288, 420)); menu.Arrange(new Rect(0, 0, 288, menu.DesiredSize.Height)); menu.UpdateLayout();
        var menuBitmap = new RenderTargetBitmap(288, (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32); menuBitmap.Render(menu);
        var menuEncoder = new PngBitmapEncoder(); menuEncoder.Frames.Add(BitmapFrame.Create(menuBitmap));
        using (var file = File.Create(Path.Combine(_output, "account-menu.png"))) menuEncoder.Save(file);
        Assert(!menu.IsOpen && PresentationSource.FromVisual(menu) is null, "Account menu is rendered without opening its native popup");
        Assert(window.SetActiveAccount("Second_Player") && Text(window, "PlayerNameText") == "Second_Player", "Selecting a saved account changes the active offline name");
        Assert(!window.SetActiveAccount("Not_Saved"), "Unknown account cannot become active through the selector");
        window.SetAuditProgress("Preparando Minecraft", .2);
        Assert(!window.SetActiveAccount("First_Player") && !window.SaveAccounts(["First_Player"]), "Game preparation locks account selection and editing");
        window.EndAuditProgress();
        Assert(window.SaveAccounts(["First_Player"]) && Text(window, "PlayerNameText") == "First_Player", "Removing the active account selects a remaining name");
        Assert(window.SaveAccounts([]) && Text(window, "PlayerNameText") == "Añadir nombre", "Deleting all accounts requires a new valid name before play");
        window.SetAuditAccounts(false, ["First_Player", "Second_Player"], "Second_Player");
        Assert(profileButton.ContextMenu is null, "Disabling multicuentas restores the edit-name control");
        window.Close();
        var profile = new ProfileDialog("Player_123");
        var profileRoot = (FrameworkElement)profile.Content;
        profile.Content = null;
        profileRoot.Measure(new Size(profile.Width, profile.Height)); profileRoot.Arrange(new Rect(0, 0, profile.Width, profile.Height)); profileRoot.UpdateLayout();
        var profileName = Descendants<TextBox>(profileRoot).Single();
        var profileSave = Descendants<Button>(profileRoot).Single(b => Equals(b.Content, "Guardar nombre"));
        Assert(profileSave.IsEnabled && Descendants<TextBlock>(profileRoot).Any(t => t.Text == "10 / 16"), "Valid offline profile shows its live character count");
        profileName.Text = "ab";
        Assert(!profileSave.IsEnabled && Descendants<TextBlock>(profileRoot).Any(t => t.Visibility == Visibility.Visible && t.Text.StartsWith("Escribe al menos 3")), "Invalid profile retains its useful validation message");
        profile.Close();
        await AuditAccountsEditor();
        AuditAccountPersistence();
        await AuditSkinCache();
        AuditRepairPrompt();
        AuditShortcut();
    }

    private static void AuditRepairPrompt()
    {
        var prompt = new RepairPrompt("Destiny Lite");
        var dialog = new Window(); DialogChrome.Create(dialog, "Reparar modpack", prompt, 470, 260);
        var root = (FrameworkElement)dialog.Content; dialog.Content = null;
        System.Windows.Documents.TextElement.SetForeground(root, (Brush)Application.Current.FindResource("Ink"));
        root.Measure(new Size(470, 260)); root.Arrange(new Rect(0, 0, 470, 260)); root.UpdateLayout();
        Assert(prompt.RemoveThirdPartyMods.IsChecked == false, "Repair confirmation never selects third-party deletion by default");
        var confirmed = false; var cancelled = false;
        prompt.Confirmed += () => confirmed = true; prompt.Cancelled += () => cancelled = true;
        var buttons = Descendants<Button>(prompt).ToArray();
        Assert(buttons.Single(b => Equals(b.Content, "Cancelar")).IsDefault && !buttons.Single(b => Equals(b.Content, "Reparar")).IsDefault,
            "Enter defaults to cancel instead of implicitly authorizing a repair");
        buttons.Single(b => Equals(b.Content, "Cancelar")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(cancelled && !confirmed, "Cancel does not authorize repair or cleanup");
        prompt.RemoveThirdPartyMods.IsChecked = true;
        buttons.Single(b => Equals(b.Content, "Reparar")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(confirmed && prompt.RemoveThirdPartyMods.IsChecked == true, "Explicit repair accepts the user's cleanup checkbox choice");
        var bitmap = new RenderTargetBitmap(470, 260, 96, 96, PixelFormats.Pbgra32); bitmap.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(_output, "repair-confirmation.png"))) encoder.Save(file);
        dialog.Close();
    }

    private static void AuditShortcut()
    {
        var directory = Path.Combine(_output, "shortcut-fixture", Guid.NewGuid().ToString("N"));
        var dataRoot = Path.Combine(directory, "isolated data") + Path.DirectorySeparatorChar;
        var shortcut = GameShortcutService.Create(directory, Environment.ProcessPath!, PackEdition.DestinyLite, dataRoot);
        object? shell = null; object? link = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            link = ((dynamic)shell).CreateShortcut(shortcut);
            var target = (string)((dynamic)link).TargetPath; var arguments = (string)((dynamic)link).Arguments;
            Assert(File.Exists(shortcut) && target.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase), "Real Windows shortcut is created only in the isolated fixture and targets the launcher executable");
            Assert(LauncherStartupOptions.TryParse(JavaArguments.Parse(arguments), out var options) && options.Edition == PackEdition.DestinyLite && options.DataRoot == Path.GetFullPath(dataRoot),
                "Shortcut arguments preserve the selected variant and isolated data directory, including spaces and trailing backslash");
            Assert(!LauncherStartupOptions.TryParse(["--edition", "42"], out _) && !LauncherStartupOptions.TryParse(["--data-root", "relative"], out _),
                "Invalid startup editions and relative data roots are rejected");
        }
        finally
        {
            if (link is not null) Marshal.FinalReleaseComObject(link);
            if (shell is not null) Marshal.FinalReleaseComObject(shell);
        }
    }

    private static async Task AuditAccountsEditor()
    {
        var original = new[] { "First_Player", "Second_Player" };
        var skinPaths = new LauncherPaths(Path.Combine(_output, "account-portrait-data", Guid.NewGuid().ToString("N")));
        var skinHandler = new SkinFixtureHandler(); using var skinHttp = new HttpClient(skinHandler);
        using var heads = new PlayerHeadService(skinPaths, skinHttp);
        var editor = new AccountsEditor(original, "First_Player", heads);
        var dialog = new Window(); DialogChrome.Create(dialog, "Cuentas", editor, 520, 440);
        var root = (FrameworkElement)dialog.Content; dialog.Content = null;
        System.Windows.Documents.TextElement.SetForeground(root, (Brush)Application.Current.FindResource("Ink"));
        void Layout() { root.Measure(new Size(520, 440)); root.Arrange(new Rect(0, 0, 520, 440)); root.UpdateLayout(); }
        Layout();
        Assert(!Descendants<TextBox>(root).Any(), "Account manager has no inline name field");
        var add = Descendants<Button>(root).Single(b => Equals(b.Content, "Añadir cuenta"));
        var remove = Descendants<Button>(root).Single(b => Equals(b.Content, "Eliminar"));
        var save = Descendants<Button>(root).Single(b => Equals(b.Content, "Guardar"));
        var addRequested = false; editor.AddRequested += () => addRequested = true;
        add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(addRequested, "The manager requests the account-type dialog");
        editor.AddLocal("first_player");
        Assert(editor.AccountNames.Count == 2 && Descendants<TextBlock>(root).Any(t => t.Text == "Esta cuenta ya está guardada."), "Duplicate offline names are rejected regardless of case");
        editor.AddLocal("ab");
        Assert(editor.AccountNames.Count == 2 && Descendants<TextBlock>(root).Any(t => t.Text.StartsWith("Usa de 3 a 16")), "Account manager validates offline names");
        editor.AddLocal("Third_Player");
        Assert(editor.AccountNames.Count == 3, "A valid offline result is added to the draft");
        remove.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(editor.AccountNames.SequenceEqual(original) && original.Length == 2, "Removing a draft account leaves the original list untouched");
        var accepted = false; editor.SaveRequested += () => accepted = true;
        editor.AddLocal("Fourth_Player"); save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(accepted && editor.AccountNames.Contains("Fourth_Player"), "Save submits the explicit account draft");
        editor.AddMicrosoft(new MicrosoftProfile("1234567890abcdef1234567890abcdef", "Fourth_Player"));
        Assert(editor.Rows.Count == 4 && editor.Rows.Count(r => r.Name == "Fourth_Player") == 2, "Local and Microsoft identities with the same nickname remain distinct");
        editor.AddMicrosoft(new MicrosoftProfile("1234567890abcdef1234567890abcdef", "Fourth_Player"));
        Assert(editor.Rows.Count == 4, "Reauthorizing the same Microsoft UUID does not add a duplicate");
        Layout();
        var portraits = Descendants<AccountIdentity>(editor).ToArray();
        Assert(portraits.Length == editor.Rows.Count && portraits.All(p => ReferenceEquals(p.GetValue(AccountIdentity.HeadServiceProperty), heads)),
            "Each account list row inherits the shared cached-head service");
        foreach (var portrait in portraits) await portrait.LoadHeadAsync();
        Assert(portraits.All(p => Descendants<Image>(p).Single(i => System.Windows.Automation.AutomationProperties.GetAutomationId(i) == "AccountHeadImage") is { Source: not null, Visibility: Visibility.Visible }),
            "Account manager rows display verified heads to the left of their names");
        var requests = skinHandler.Requests;
        foreach (var portrait in portraits) await portrait.LoadHeadAsync();
        Assert(skinHandler.Requests == requests, "Refreshing account rows reuses disk portraits without repeated network requests");
        var bitmap = new RenderTargetBitmap(520, 440, 96, 96, PixelFormats.Pbgra32); bitmap.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(Path.Combine(_output, "accounts.png"))) encoder.Save(file);
        Assert(!dialog.IsVisible && PresentationSource.FromVisual(root) is null, "Account manager is rendered without opening a window");
        dialog.Close();
    }

    private static void AuditAccountPersistence()
    {
        var paths = new LauncherPaths(Path.Combine(_output, "accounts-data", Guid.NewGuid().ToString("N")));
        var service = new ConfigService(paths);
        File.WriteAllText(paths.ConfigFile, JsonSerializer.Serialize(new { PlayerName = "Legacy_User", InstallDirectory = paths.InstallDirectory, RamGb = 9, JavaArguments = "-Dtest=retained" }));
        var config = service.Load();
        Assert(!config.MultiAccountEnabled && config.Accounts.SequenceEqual(new[] { "Legacy_User" }), "Legacy profile migrates in memory without enabling multicuentas");
        config.MultiAccountEnabled = true; config.Accounts.AddRange(["Second_User", "second_user", "bad name", "ab"]);
        config.PlayerName = "Second_User"; service.Save(config);
        var loaded = service.Load();
        Assert(loaded.MultiAccountEnabled && loaded.PlayerName == "Second_User" && loaded.Accounts.Count == 2
            && loaded.InstallDirectory == paths.InstallDirectory && loaded.RamGb == 9 && loaded.JavaArguments == "-Dtest=retained", "Account selection persists alongside existing paths, RAM and JVM flags");
        loaded.MultiAccountEnabled = false; service.Save(loaded);
        loaded = service.Load();
        Assert(!loaded.MultiAccountEnabled && loaded.Accounts.Count == 2, "Disabling multicuentas keeps the saved account list for later use");
        loaded.Accounts.Clear(); loaded.PlayerName = ""; loaded.MultiAccountEnabled = true; service.Save(loaded);
        Assert(service.Load().Accounts.Count == 0 && service.Load().PlayerName == "", "An empty account list persists without resurrecting a removed profile");
    }

    private static async Task AuditSkinCache()
    {
        var paths = new LauncherPaths(Path.Combine(_output, "skin-data", Guid.NewGuid().ToString("N")));
        var handler = new SkinFixtureHandler(); using var http = new HttpClient(handler);
        using var service = new PlayerHeadService(paths, http);
        var image = await service.GetHeadAsync("Skin_Player", CancellationToken.None);
        Assert(image is { PixelWidth: 8, PixelHeight: 8, IsFrozen: true } && handler.Requests == 3, "Verified public skin is cropped to an undeformed frozen 8x8 head");
        var pixel = new byte[4]; new FormatConvertedBitmap(image!, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(1, 1, 1, 1), pixel, 4, 0);
        Assert(pixel[2] == 200 && pixel[1] == 80 && pixel[0] == 30, "Cached head uses the face region rather than the whole skin");
        new FormatConvertedBitmap(image!, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
        Assert(pixel[0] == 220 && pixel[2] == 10, "Skin hat layer is composited over the face");
        using var secondService = new PlayerHeadService(paths, http);
        Assert(await secondService.GetCachedHeadAsync("skin_player", CancellationToken.None) is not null
            && await secondService.GetHeadAsync("SKIN_PLAYER", CancellationToken.None) is not null && handler.Requests == 3,
            "Disk cache survives new service instances and case changes without network requests");
        var identity = new AccountIdentity { DataContext = "Skin_Player" };
        identity.SetValue(AccountIdentity.HeadServiceProperty, service);
        await identity.LoadHeadAsync();
        var portrait = Descendants<Image>(identity).Single(i => System.Windows.Automation.AutomationProperties.GetAutomationId(i) == "AccountHeadImage");
        Assert(portrait.Source is not null && portrait.Visibility == Visibility.Visible && handler.Requests == 3,
            "Dropdown account identity shows its cached portrait without fetching again");
        identity.DataContext = "Another_Player";
        Assert(portrait.Source is null && portrait.Visibility == Visibility.Collapsed,
            "Changing a row's account clears the previous player's head before loading the next");
        var cacheFile = Directory.GetFiles(Path.Combine(paths.Cache, "player-heads"), "*.png").Single();
        File.SetLastWriteTimeUtc(cacheFile, DateTime.UtcNow.AddDays(-8)); handler.Unavailable = true;
        Assert(await service.GetHeadAsync("Skin_Player", CancellationToken.None) is not null && handler.Requests == 4,
            "Expired cache remains visible when the skin service fails");
        Assert(await service.GetHeadAsync("Skin_Player", CancellationToken.None) is not null && handler.Requests == 4,
            "Failed refreshes back off instead of repeatedly requesting a skin");
        Assert(await service.GetHeadAsync("Unknown_User", CancellationToken.None) is null
            && Directory.GetFiles(Path.Combine(paths.Cache, "player-heads"), "*.png").Length == 1,
            "Unknown or unavailable profiles never cache a service's Steve fallback");
        Assert(await service.GetHeadAsync("bad name", CancellationToken.None) is null && handler.Requests == 5,
            "Invalid offline names never trigger a skin lookup");
        handler.Unavailable = false;
        await File.WriteAllTextAsync(cacheFile, "corrupt image"); File.Delete(cacheFile + ".retry");
        Assert(await service.GetHeadAsync("Skin_Player", CancellationToken.None) is not null && handler.Requests == 8,
            "Corrupt cache entries recover from the verified texture without breaking the profile");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { await service.GetHeadAsync("Cancelled_User", cancelled.Token); throw new Exception("Cancellation ignored"); }
        catch (OperationCanceledException) { Assert(true, "Skin requests honor cancellation when switching profiles or starting a game"); }
        if (_remoteSkin)
        {
            using var live = new PlayerHeadService(new LauncherPaths(Path.Combine(_output, "public-skin-data", Guid.NewGuid().ToString("N"))));
            var publicHead = await live.GetHeadAsync("Notch", CancellationToken.None);
            Assert(publicHead is { PixelWidth: 8, PixelHeight: 8 }, "Live public Mojang texture resolves and renders a head in an isolated cache");
        }
    }

    private static async Task AuditGameLifetime()
    {
        var root = Path.Combine(_output, "game-lifetime-data", Guid.NewGuid().ToString("N"));
        var window = new MainWindow(previewMode: true, dataRoot: root)
            { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        window.Show();
        await Idle();
        window.SetAuditState("1.4.7", Check("1.4.7", false));
        var news = Get<NewsCarousel>(window, "News");
        var width = window.Width;
        var height = window.Height;
        using (var unstarted = new Process())
        {
            try { await window.FollowGameProcessAsync(unstarted); throw new Exception("Unstarted game accepted"); }
            catch (InvalidOperationException) { }
            Assert(window.IsVisible, "An unstarted game process cannot hide the launcher");
        }

        window.SetAuditProgress("Preparando Minecraft", .4);
        var readyGate = new TaskCompletionSource<bool>();
        window.GameWindowReady = (_, token) => readyGate.Task.WaitAsync(token);
        using (var starting = StartGameFixture(1800, 0))
        {
            var waiting = window.FollowGameProcessAsync(starting);
            Assert(window.IsVisible && Get<TextBlock>(window, "PrimaryLabel").Text == "INICIANDO…", "Launcher stays visible while Java has not created a game window");
            readyGate.SetResult(true); await Idle();
            Assert(!window.IsVisible, "Launcher hides only after the game-window readiness signal");
            Assert(await waiting == 0 && window.IsVisible, "Launcher still returns after a delayed game start exits normally");
        }
        window.GameWindowReady = null;
        using var unrelated = StartGameFixture(30000, 0);
        using (var game = StartGameFixture(11000, 0))
        {
            var filesBefore = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith(".log")).ToDictionary(f => f, File.ReadAllBytes);
            var session = window.FollowGameProcessAsync(game);
            Assert(!window.IsVisible && !session.IsCompleted, "Launcher hides while the actual game process remains alive");
            Assert(!Get<Button>(window, "PrimaryButton").IsEnabled && !Get<Button>(window, "InstallationNav").IsEnabled,
                "Play and installation stay locked during the game session");
            Assert(!news.IsPlaying && !Get<ProgressBar>(window, "Progress").IsIndeterminate,
                "Hidden launcher stops carousel and indeterminate progress animations");
            var linkChannel = LauncherLinks.Channel(window.DataPaths.Root);
            using var linkLifetime = new CancellationTokenSource();
            var linkListener = LauncherLinks.ListenAsync(linkChannel,
                section => window.Dispatcher.BeginInvoke(() => window.OpenSection(section)), linkLifetime.Token);
            Assert(await LauncherLinks.ForwardAsync(linkChannel, LauncherSection.Home), "The running launcher receives a deep link");
            await Idle();
            var linkAlert = Application.Current.Windows.OfType<Window>().SingleOrDefault(dialog => dialog.Title == LauncherLinks.GameRunningTitle);
            Assert(linkAlert is { IsVisible: true, Topmost: true } && !window.IsVisible && !game.HasExited,
                "A link during play opens a warning without restoring the launcher or stopping the game");
            Assert(await LauncherLinks.ForwardAsync(linkChannel, LauncherSection.Settings), "A second deep link can change the queued section");
            await Idle();
            Assert(Application.Current.Windows.OfType<Window>().Count(dialog => dialog.Title == LauncherLinks.GameRunningTitle) == 1,
                "Repeated links reuse the existing warning");
            Capture(linkAlert!, "deep-link-game-running");
            linkLifetime.Cancel();
            await linkListener;
            var heartbeats = 0;
            var responsiveness = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            responsiveness.Tick += (_, _) => heartbeats++;
            responsiveness.Start();
            await Task.Delay(650);
            responsiveness.Stop();
            Assert(heartbeats >= 2, "OS process wait leaves the UI dispatcher responsive");
            var rejectedDuplicate = false;
            try { await window.FollowGameProcessAsync(game); }
            catch (InvalidOperationException) { rejectedDuplicate = true; }
            Assert(rejectedDuplicate, "A second game watcher cannot replace the active session");
            var slide = news.CurrentIndex;
            using var self = Process.GetCurrentProcess();
            self.Refresh();
            var cpuBefore = self.TotalProcessorTime;
            var elapsed = Stopwatch.StartNew();
            await Task.Delay(6000);
            self.Refresh();
            var cpuMs = (self.TotalProcessorTime - cpuBefore).TotalMilliseconds;
            var cpuPercentOneCore = cpuMs / elapsed.Elapsed.TotalMilliseconds * 100;
            File.WriteAllText(Path.Combine(_output, "background-measurement.json"), JsonSerializer.Serialize(new
            {
                sampleSeconds = elapsed.Elapsed.TotalSeconds,
                cpuMilliseconds = cpuMs,
                cpuPercentOfOneCore = cpuPercentOneCore,
                workingSetMiB = self.WorkingSet64 / 1048576d,
                privateMiB = self.PrivateMemorySize64 / 1048576d,
                note = "Isolated WPF test host, potentially including prior render tests; not the published launcher or a real Minecraft session. No forced GC or working-set trimming."
            }, new JsonSerializerOptions { WriteIndented = true }));
            Assert(!session.IsCompleted && !window.IsVisible && !news.IsPlaying && news.CurrentIndex == slide,
                "Carousel remains stopped beyond its normal five-second interval throughout the game");
            var exitCode = await session.WaitAsync(TimeSpan.FromSeconds(10));
            window.EndAuditProgress();
            await Idle();
            Assert(!linkAlert!.IsVisible && Get<ContentControl>(window, "SettingsPageHost").IsVisible,
                "Game exit closes the warning and opens the most recent requested section");
            window.OpenSection(LauncherSection.Home);
            Assert(filesBefore.All(f => File.Exists(f.Key) && f.Value.SequenceEqual(File.ReadAllBytes(f.Key))),
                "Background wait and restoration preserve the isolated profile and installation files");
            window.SetAuditState("1.4.7", Check("1.4.7", false));
            Assert(exitCode == 0 && window.IsVisible && window.WindowState == WindowState.Normal,
                "Normal game exit restores the launcher automatically");
            Assert(!unrelated.HasExited, "Restoration follows the launched process, independent of unrelated processes");
            Assert(window.Width == width && window.Height == height && Get<Button>(window, "PrimaryButton").IsEnabled,
                "Restored launcher retains its size and can launch another session");
            Capture(window, "game-exit-restored");
        }
        // Never leave the test's own long-lived helper behind. This is not Java or user data.
        unrelated.Kill();
        await unrelated.WaitForExitAsync();

        window.SetAuditProgress("Preparando Minecraft", .7);
        window.WindowState = WindowState.Minimized;
        using (var crash = StartGameFixture(350, 23))
        {
            var exitCode = await window.FollowGameProcessAsync(crash).WaitAsync(TimeSpan.FromSeconds(5));
            window.EndAuditProgress();
            Assert(exitCode == 23 && window.IsVisible && window.WindowState == WindowState.Normal,
                "Abnormal game exit restores even a previously minimized launcher and retains the error code");
        }
        using (var instant = StartGameFixture(0, 7))
        {
            await instant.WaitForExitAsync();
            window.SetAuditProgress("Preparando Minecraft", .7);
            Assert(await window.FollowGameProcessAsync(instant) == 7 && window.IsVisible,
                "An already-exited game is handled without losing the exit notification");
            window.EndAuditProgress();
        }
        window.Close();
    }

    private static Process StartGameFixture(int milliseconds, int exitCode)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--game-process");
        start.ArgumentList.Add(milliseconds.ToString());
        start.ArgumentList.Add(exitCode.ToString());
        return Process.Start(start)!;
    }
    private static PackUpdateCheck Check(string version, bool changed, string slug = "destiny") => new(new PackManifest { PackId = slug, Version = version }, changed ? [new PackManifestFile { Path = "mods/fixture.jar" }] : [], [], []);
    private static string Text(Window w, string name) => Get<TextBlock>(w, name).Text;
    private static T Get<T>(Window w, string name) where T : FrameworkElement => (T)w.FindName(name);
    private static void Assert(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); Passed.Add(name); }
    private static double Contrast(Color first, Color second)
    {
        static double Channel(byte c) { var s = c / 255d; return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4); }
        static double Light(Color c) => .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
        var a = Light(first); var b = Light(second); return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
    private static async Task Idle() { await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); await Task.Delay(210); }
    private static async Task NewsSettled(NewsCarousel news)
    {
        var outgoing = (Image)news.FindName("PreviousImage");
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (outgoing.Source is not null && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert(outgoing.Source is null, "News transition finishes and releases its animation frames");
    }
    private static void HorizontalBounds(Window window, FrameworkElement control, string description)
    {
        var bounds = control.TransformToAncestor(window).TransformBounds(new Rect(control.RenderSize));
        Assert(bounds.Left >= -1 && bounds.Right <= window.ActualWidth + 1 && bounds.Width > 0, description);
    }
    private static void Capture(Window window, string name, double scale = 1, FrameworkElement? crop = null)
    {
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * scale), (int)Math.Ceiling(window.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(window);
        BitmapSource frame = bitmap;
        if (crop is not null)
        {
            var bounds = crop.TransformToAncestor(window).TransformBounds(new Rect(crop.RenderSize));
            var x = (int)Math.Floor(bounds.Left * scale);
            var y = (int)Math.Floor(bounds.Top * scale);
            frame = new CroppedBitmap(bitmap, new Int32Rect(x, y, (int)Math.Ceiling(bounds.Right * scale) - x, (int)Math.Ceiling(bounds.Bottom * scale) - y));
        }
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(frame));
        using var file = File.Create(Path.Combine(_output, name + ".png")); encoder.Save(file);
    }

    private static void AssertNativeCorners(Window window)
    {
        // RenderTargetBitmap cannot reveal the opaque HWND outside the WPF clip.
        var handle = new WindowInteropHelper(window).Handle;
        var region = CreateRectRgn(0, 0, 0, 0);
        try
        {
            var hasBounds = GetWindowRect(handle, out var bounds);
            Assert(GetWindowRgn(handle, region) > 0 && hasBounds, "Native window has a readable clipping region");
            var dpi = VisualTreeHelper.GetDpi(window);
            var dx = (int)Math.Round(2 * dpi.DpiScaleX);
            var dy = (int)Math.Round(6 * dpi.DpiScaleY);
            var width = bounds.Right - bounds.Left;
            var height = bounds.Bottom - bounds.Top;
            foreach (var (x, y) in new[] { (dx, dy), (width - 1 - dx, dy), (dx, height - 1 - dy), (width - 1 - dx, height - 1 - dy) })
                Assert(!PtInRegion(region, x, y), $"Native corner excludes the transparent outer band at {width}x{height} ({x}, {y})");
            Assert(PtInRegion(region, (int)Math.Round(10 * dpi.DpiScaleX), (int)Math.Round(10 * dpi.DpiScaleY)), "Native rounding preserves content inside the visible curve");
        }
        finally { DeleteObject(region); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(IntPtr window, IntPtr region);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PtInRegion(IntPtr region, int x, int y);
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr obj);

    private static void CaptureLogoComparison(Window window)
    {
        var board = new Grid { Width = 720, Height = 150, Background = new SolidColorBrush(Color.FromRgb(18, 19, 16)) };
        var original = new BitmapImage(new Uri("pack://application:,,,/DestinyLauncher;component/Assets/Brand/destiny-emblem.png"));
        var optimized = Get<Image>(window, "TitleEmblem").Source;
        var variants = new[] { ("Antes · 22 px", 22d, (ImageSource)original, BitmapScalingMode.LowQuality), ("Alta calidad · 22 px", 22d, optimized, BitmapScalingMode.HighQuality), ("Título anterior · 28 px", 28d, optimized, BitmapScalingMode.HighQuality), ("Cabecera · 43 px", 43d, optimized, BitmapScalingMode.HighQuality) };
        for (var i = 0; i < variants.Length; i++)
        {
            board.ColumnDefinitions.Add(new ColumnDefinition());
            var (title, size, source, sampling) = variants[i];
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var logo = new Image { Source = source, Width = size, Height = size, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(logo, sampling);
            panel.Children.Add(new Border { Height = 50, Child = logo });
            panel.Children.Add(new TextBlock { Text = title, Foreground = Brushes.Wheat, FontSize = 11, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            Grid.SetColumn(panel, i); board.Children.Add(panel);
        }
        board.Measure(new Size(720, 150)); board.Arrange(new Rect(0, 0, 720, 150)); board.UpdateLayout();
        var image = new RenderTargetBitmap(720, 150, 96, 96, PixelFormats.Pbgra32); image.Render(board);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(_output, "logo-sampling-comparison.png")); encoder.Save(file);
    }
}
