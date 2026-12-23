using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using DestinyLauncher;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

internal static partial class Program
{
    private static async Task AuditStartupStop(MainWindow window)
    {
        using var cancel = new CancellationTokenSource();
        window.BeginControl(cancel);
        window.SetAuditProgress("Preparando Minecraft", .4);
        window.GameWindowReady = async (_, token) => { await Task.Delay(20000, token); return true; };
        var pid = Path.Combine(window.DataPaths.Root, "child.pid");
        using var other = StartGameFixture(20000, 0);
        using var game = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--startup-tree", pid } })!;
        try
        {
            var wait = window.FollowGameProcessAsync(game, startup: cancel.Token);
            for (int i = 0; i < 150 && !File.Exists(pid); i++) await Task.Delay(40);
            await Task.Delay(100);
            using var child = Process.GetProcessById(int.Parse(File.ReadAllText(pid)));
            Capture(window, "starting");
            Get<Button>(window, "CancelDownloadButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            try { await wait.WaitAsync(TimeSpan.FromSeconds(6)); throw new Exception("Startup ignored cancellation"); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
            Assert(game.HasExited && child.HasExited && !other.HasExited && window.IsVisible, "Only the owned process tree exits on startup cancellation");
        }
        finally
        {
            await MinecraftGameSession.StopStartupAsync(game);
            await MinecraftGameSession.StopStartupAsync(other);
            window.EndAuditProgress();
        }
    }

    private static async Task AuditJvmStop(MainWindow window, string java)
    {
        var paths = window.DataPaths;
        var source = Path.Combine(paths.Root, "StartupFixture.java");
        File.WriteAllText(source, "class StartupFixture { public static void main(String[] args) throws Exception { System.out.println(123); Thread.sleep(20000); } }");
        var config = Path.Combine(paths.GameDirectory, "config", "user.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, "original");
        await using var profile = await GameProfileSession.BeginAsync(paths, "destiny-lite", CancellationToken.None);
        using var cancel = new CancellationTokenSource();
        window.BeginControl(cancel);
        window.SetAuditProgress("Preparando Minecraft", .4);
        var process = new Process { StartInfo = new ProcessStartInfo(java) { RedirectStandardOutput = true, ArgumentList = { source } } };
        using var session = MinecraftGameSession.Start(process, profile);
        try
        {
            await profile.AttachProcessAsync(process, CancellationToken.None);
            Assert(await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) == "123", "JVM fixture reached startup");
            var waiting = window.FollowGameProcessAsync(process, session: session, startup: cancel.Token);
            Get<Button>(window, "CancelDownloadButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            try { await waiting.WaitAsync(TimeSpan.FromSeconds(6)); throw new Exception("JVM left running"); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            Assert(process.HasExited, "JVM exits before the launcher returns");
        }
        finally
        {
            await MinecraftGameSession.StopStartupAsync(process);
            await session.CompleteAsync(aborted: true);
            window.EndAuditProgress();
        }
        Assert(File.ReadAllText(config) == "original", "Cancel restored previous live profile");
        await using var retry = await GameProfileSession.BeginAsync(paths, "destiny", CancellationToken.None);
        Assert(true, "A second launch acquires the profile lock");
    }

    private sealed class TransferFixture : HttpMessageHandler
    {
        public int First;
        public bool Block = true;
        public TaskCompletionSource Second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var first = request.RequestUri!.AbsolutePath == "/first";
            if (first) First++;
            else if (Block) { Second.TrySetResult(); await Task.Delay(20000, token); }
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent([first ? (byte)1 : (byte)2]) };
        }
    }

    private static async Task AuditTransfers()
    {
        foreach (var keep in new[] { true, false })
        {
            var paths = new LauncherPaths(Path.Combine(_output, "transfers", Guid.NewGuid().ToString("N")));
            paths.Ensure();
            var pack = new LauncherConfig().Destiny;
            var fixture = new TransferFixture();
            using var http = new HttpClient(fixture);
            var updater = new GitHubPackUpdater(paths, new AppLogger(paths), http);
            var manifest = new PackManifest { PackId = pack.Slug, Version = "1" };
            foreach (var name in new[] { "first", "second" })
                manifest.Files.Add(new PackManifestFile { Path = "mods/" + name + ".jar", Size = 1,
                    Sha256 = Convert.ToHexString(SHA256.HashData(new byte[] { name == "first" ? (byte)1 : (byte)2 })), Url = "https://example.invalid/" + name });
            var check = new PackUpdateCheck(manifest, manifest.Files, [], []);
            var mods = Path.Combine(paths.Instance(pack.Slug), "mods");
            Directory.CreateDirectory(mods);
            var user = Path.Combine(mods, "personal.jar");
            File.WriteAllText(user, "keep");
            using var cts = new CancellationTokenSource();
            long offered = 0;
            var progress = new LaunchControl(_ => {}, bytes => { offered = bytes; return Task.FromResult(keep); });
            var install = updater.ApplyAsync(pack, check, progress, cts.Token);
            await fixture.Second.Task.WaitAsync(TimeSpan.FromSeconds(4));
            cts.Cancel();
            try { await install; throw new Exception("Installation did not stop"); }
            catch (OperationCanceledException) { }
            Assert(offered == 1 && Directory.GetFiles(mods).Length == 1 && File.ReadAllText(user) == "keep", "Only verified files offered, personal files untouched");
            fixture.Block = false;
            await updater.ApplyAsync(pack, check, progress, CancellationToken.None);
            Assert(fixture.First == (keep ? 1 : 2) && File.ReadAllText(user) == "keep" && Directory.GetFiles(mods).Length == 3, $"Verified file reuse matches choice keep={keep}");
        }

        using var stop = new CancellationTokenSource();
        var fixtureRoot = Path.Combine(_output, "batch", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixtureRoot);
        var source = new TransferFixture();
        var batch = new LaunchControl(_ => {});
        using var transport = new HttpClient(new LaunchControl.TransferHandler(batch, stop.Token, source));
        var parameters = CmlLib.Core.MinecraftLauncherParameters.CreateDefault(new CmlLib.Core.MinecraftPath(fixtureRoot), transport);
        var installer = new StagedGameInstaller(parameters.GameInstaller!, batch);
        var target = Path.Combine(fixtureRoot, "test.jar");
        var gameFile = new CmlLib.Core.Files.GameFile("test.jar") { Path = target, Url = "https://example.invalid/second", Size = 1 };
        var pending = installer.Install([gameFile], null, null, stop.Token).AsTask();
        await source.Second.Task.WaitAsync(TimeSpan.FromSeconds(3));
        stop.Cancel();
        try { await pending.WaitAsync(TimeSpan.FromSeconds(4)); throw new Exception("CmlLib ignored cancellation"); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Assert(!File.Exists(target) && !Directory.EnumerateFiles(fixtureRoot, "*.part").Any(), "Canceled CmlLib batch leaves no partial jar");

        using var transfer = new CancellationTokenSource();
        var control = new LaunchControl(_ => {});
        using var client = new HttpClient(new LaunchControl.TransferHandler(control, transfer.Token, new TransferFixture()));
        using var stream = await client.GetStreamAsync("https://example.invalid/first");
        control.Pause(("Descargando Minecraft", 0));
        var read = stream.ReadAsync(new byte[1].AsMemory()).AsTask();
        Assert(!read.IsCompleted, "Game client pauses an open response");
        transfer.Cancel();
        try { await read; throw new Exception("Paused HTTP request ignored cancellation"); }
        catch (OperationCanceledException) { Assert(true, "Game client stops a paused read"); }
    }
}
