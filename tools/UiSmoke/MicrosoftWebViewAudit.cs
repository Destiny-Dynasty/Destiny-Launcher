using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CmlLib.Core.Auth.Microsoft;
using DestinyLauncher;
using DestinyLauncher.Services;
using XboxAuthNet.Game.OAuth;
using XboxAuthNet.OAuth.CodeFlow;
using XboxAuthNet.OAuth.CodeFlow.Parameters;

internal static partial class Program
{
    private static async Task AuditMicrosoftProfile()
    {
        Assert(SisuExperiment.Enabled, "Microsoft sign in is enabled in the production build");
        var window = new MainWindow(previewMode: true, dataRoot: Path.Combine(_output, "data"))
        { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        window.Show(); await Idle();
        var close = window.Dispatcher.BeginInvoke(new Action(async () =>
        {
            var dialog = Application.Current.Windows.OfType<ProfileDialog>().Single(w => w.IsVisible);
            var button = Descendants<Button>(dialog).Single(b => Equals(b.Content, "Iniciar sesión con Microsoft"));
            Assert(button.IsEnabled, "The profile card offers Microsoft sign in without enabling multicuentas");
            Assert(Descendants<Button>(dialog).Any(b => Equals(b.Content, "Guardar nombre")), "Existing offline-name editing remains available");
            await Task.Delay(350); Capture(dialog, "microsoft-entry");
            Descendants<Button>(dialog).Single(b => Equals(b.Content, "Cancelar")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }));
        Get<Button>(window, "ProfileButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await close;
        Assert(!File.Exists(Path.Combine(window.DataPaths.Root, "microsoft-accounts.bin")), "Canceling profile choice stores no Microsoft identity");
        var field = typeof(MainWindow).GetField("_config", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var config = (DestinyLauncher.Models.LauncherConfig)field.GetValue(window)!;
        config.MicrosoftAccountId = "1234567890abcdef1234567890abcdef";
        window.SetAuditState("", playerName: "Premium_Fixture");
        var accountType = Get<StackPanel>(window, "PlayerAccountType");
        Assert(accountType.Visibility == Visibility.Visible && Descendants<System.Windows.Controls.Image>(accountType).Any(i => ReferenceEquals(i.Source, MicrosoftBrand.Symbol)), "Selected Microsoft identity has the official symbol and visible account-type label");
        var menu = Get<Button>(window, "ProfileButton").ContextMenu;
        Assert(menu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "Cerrar sesión de Microsoft")), "Premium profile exposes local sign out");
        Capture(window, "microsoft-selected");
        window.Close();
    }
    private static async Task AuditMicrosoftWebView()
    {
        var paths = new LauncherPaths(Path.Combine(_output, "data")); paths.Ensure();
        var owner = new Window { Width = 100, Height = 100, ShowActivated = false, ShowInTaskbar = false,
            Left = -32000, Top = -32000, WindowStartupLocation = WindowStartupLocation.Manual };
        owner.Show();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var loaded = false;
        var web = new MicrosoftWebUi(owner, paths);
        web.PageLoaded += () => { loaded = true; cancel.Cancel(); };
        using var http = new System.Net.Http.HttpClient();
        var api = JELoginHandler.DefaultMicrosoftOAuthClientInfo.CreateApiClientForOAuthCode(http);
        var uri = new Uri(api.CreateAuthorizeCodeUrl(new CodeFlowAuthorizationParameter { State = new string('a', 64), Prompt = "select_account" }));
        try { await web.DisplayDialogAndInterceptUri(uri, new ProbeChecker(), cancel.Token); }
        catch (OperationCanceledException) { }
        using var fixture = new System.Net.Http.HttpClient(new BrowserFixture());
        var service = new MicrosoftAccountService(paths, file => new ProtectedMicrosoftStorage(file), fixture);
        string? link = null;
        var dialog = new MicrosoftSignInDialog(service, paths, url => link = url) { Owner = owner };
        dialog.Show();
        try
        {
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            Window? page = null;
            while (timeout.Elapsed.TotalSeconds < 20)
            {
                page = dialog.OwnedWindows.Cast<Window>().FirstOrDefault();
                if (page is not null && Descendants<TextBlock>(page).Any(t => t.Text.StartsWith("https://"))) break;
                await Task.Delay(100);
            }
            Assert(page is not null && Descendants<TextBlock>(page).Any(t => t.Text.StartsWith("https://") && !t.Text.Contains('?')),
                "Embedded sign-in shows the current origin without OAuth query parameters");
            Capture(page!, "origen");
            Descendants<Button>(page!).Single(b => Equals(b.Content, "Abrir en el navegador")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            for (int i = 0; i < 50 && link is null; i++) await Task.Delay(100);
            await Idle();
            Capture(dialog, "codigo");
            Assert(link == "https://www.microsoft.com/link" && Descendants<TextBlock>(dialog).Any(t => t.Text == "TEST1234"),
                "Switching closes the integrated page and opens only the verification URL");
        }
        finally { dialog.Close(); owner.Close(); }
        await Idle();
        Assert(loaded, "The installed WebView2 runtime initializes InPrivate and loads the real Microsoft sign-in page");
        Assert(!File.Exists(Path.Combine(paths.Root, "microsoft-accounts.bin")), "Loading and canceling the Microsoft page creates no saved identity");
    }
    private sealed class BrowserFixture : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri?.AbsoluteUri != "https://login.live.com/oauth20_connect.srf") throw new InvalidOperationException();
            return Task.FromResult(new System.Net.Http.HttpResponseMessage
            {
                Content = new System.Net.Http.StringContent(System.Text.Json.JsonSerializer.Serialize(new
                {
                    verification_uri = "https://www.microsoft.com/link", device_code = "fixture-private",
                    user_code = "TEST1234", expires_in = 60, interval = 5
                }))
            });
        }
    }
    private sealed class ProbeChecker : ICodeFlowUrlChecker
    {
        public CodeFlowAuthorizationResult GetAuthCodeResult(Uri uri) => default;
    }
}
