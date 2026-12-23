using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CmlLib.Core.Auth;
using DestinyLauncher.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using XboxAuthNet.OAuth.CodeFlow;

namespace DestinyLauncher;

internal sealed class MicrosoftSignInDialog : Window
{
    private readonly CancellationTokenSource _cancel = new();
    internal MSession? Session { get; private set; }
    internal MicrosoftSignInDialog(MicrosoftAccountService service, LauncherPaths paths, Action<string>? openUrl = null)
    {
        var body = new StackPanel { Margin = new Thickness(24) };
        var status = new TextBlock { Text = "Conectando con Microsoft…", TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 24), Foreground = ProfileDialog.ResourceBrush("Muted") };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        body.Children.Add(status);
        var code = new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = ProfileDialog.ResourceBrush("Gold"), Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetLiveSetting(code, AutomationLiveSetting.Polite);
        body.Children.Add(code);
        var hint = new TextBlock { Text = "Usa solo el código que acabas de solicitar aquí. No lo compartas con nadie.",
            Foreground = ProfileDialog.ResourceBrush("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) };
        body.Children.Add(hint);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = ProfileDialog.DialogButton("Cancelar", false); cancel.Click += (_, _) => Close(); actions.Children.Add(cancel);
        var retry = ProfileDialog.DialogButton("Reintentar", true); retry.Margin = new Thickness(10, 0, 0, 0); retry.Visibility = Visibility.Collapsed;
        var external = ProfileDialog.DialogButton("Abrir en el navegador", false);
        external.Margin = new Thickness(10, 0, 0, 0);
        actions.Children.Add(retry); actions.Children.Add(external); body.Children.Add(actions);
        DialogChrome.Create(this, "Iniciar sesión con Microsoft", body, 548, 230);
        SizeToContent = SizeToContent.Height;
        var token = _cancel.Token;
        void OpenBrowser()
        {
            openUrl ??= url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            try { openUrl(MicrosoftDeviceLogin.VerificationUrl); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            { status.Text = "Abre https://www.microsoft.com/link en tu navegador e introduce este código."; }
        }
        void ShowCode(string value)
        {
            if (token.IsCancellationRequested) return;
            status.Text = "Introduce este código en https://www.microsoft.com/link y sigue los pasos de Microsoft. Esta ventana se actualizará automáticamente.";
            code.Text = value;
            code.Visibility = hint.Visibility = external.Visibility = Visibility.Visible;
            external.Content = "Volver a abrir el navegador";
            OpenBrowser();
        }
        void Reset()
        {
            code.Text = "";
            code.Visibility = hint.Visibility = external.Visibility = retry.Visibility = Visibility.Collapsed;
            external.Content = "Abrir en el navegador";
        }
        async Task Link(bool useBrowser)
        {
            Reset();
            status.Text = "Conectando con Microsoft…"; status.Foreground = ProfileDialog.ResourceBrush("Muted");
            var active = true;
            var progress = new Progress<string>(text =>
            {
                if (!active || token.IsCancellationRequested) return;
                Reset();
                status.Text = text;
            });
            try
            {
                if (!useBrowser)
                {
                    var web = new MicrosoftWebUi(this, paths);
                    try { Session = await service.SignInAsync(web, progress, token); }
                    catch (OperationCanceledException) when (web.BrowserRequested && !token.IsCancellationRequested) { useBrowser = true; }
                }
                if (useBrowser)
                {
                    status.Text = "Solicitando un código a Microsoft…";
                    Session = await service.SignInWithBrowserAsync(ShowCode, progress, token);
                }
                if (!token.IsCancellationRequested) DialogResult = true;
            }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) return;
                Reset();
                status.Text = MicrosoftAccountService.FriendlyError(error); status.Foreground = ProfileDialog.ResourceBrush("Error");
                retry.Visibility = external.Visibility = Visibility.Visible;
            }
            finally { active = false; }
        }
        Loaded += async (_, _) => await Link(false);
        retry.Click += async (_, _) => await Link(false);
        external.Click += async (_, _) => { if (code.Text.Length > 0) OpenBrowser(); else await Link(true); };
        Closed += (_, _) => { _cancel.Cancel(); _cancel.Dispose(); };
    }
}

// A WebView2 window showing Microsoft's own pages. The application never reads
// passwords, page HTML, form fields, cookies or web messages.
internal sealed class MicrosoftWebUi(Window owner, LauncherPaths paths) : IWebUI
{
    internal event Action? PageLoaded;
    internal bool BrowserRequested { get; private set; }
    public Task<CodeFlowAuthorizationResult> DisplayDialogAndInterceptUri(Uri uri, ICodeFlowUrlChecker checker, CancellationToken cancel)
        => owner.Dispatcher.InvokeAsync(() => ShowAsync(uri, checker, cancel)).Task.Unwrap();
    public Task DisplayDialogAndNavigateUri(Uri uri, CancellationToken cancel)
        => throw new NotSupportedException("Este método de inicio de sesión requiere el navegador integrado.");

    internal static bool IsCallback(Uri uri) => uri.Scheme == "https" && uri.Host.Equals("login.live.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.Equals("/oauth20_desktop.srf", StringComparison.Ordinal);
    internal static string? State(Uri uri)
    {
        foreach (var part in uri.Query.TrimStart('?').Split('&'))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && pair[0] == "state") return Uri.UnescapeDataString(pair[1]);
        }
        return null;
    }
    private async Task<CodeFlowAuthorizationResult> ShowAsync(Uri uri, ICodeFlowUrlChecker checker, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (uri.Scheme != "https" || uri.Host != "login.live.com") throw new InvalidOperationException("Dirección de Microsoft inválida.");
        var state = State(uri);
        if (string.IsNullOrEmpty(state)) throw new InvalidOperationException("Falta el estado de autenticación.");
        var done = new TaskCompletionSource<CodeFlowAuthorizationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = new Window { Owner = owner, ShowInTaskbar = false };
        var browser = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.White };
        var content = new DockPanel { Margin = new Thickness(1) };
        var toolbar = new DockPanel { Margin = new Thickness(18, 10, 14, 12) };
        DockPanel.SetDock(toolbar, Dock.Top);
        content.Children.Add(toolbar);
        var external = ProfileDialog.DialogButton("Abrir en el navegador", false);
        external.ToolTip = "Inicia sesión con un código en www.microsoft.com/link";
        external.Click += (_, _) =>
        {
            if (done.Task.IsCompleted) return;
            BrowserRequested = true;
            done.TrySetCanceled();
        };
        DockPanel.SetDock(external, Dock.Right);
        toolbar.Children.Add(external);
        var origin = new TextBlock { Text = "Conectando…", VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0),
            Foreground = ProfileDialog.ResourceBrush("Muted") };
        toolbar.Children.Add(origin);
        content.Children.Add(browser);
        DialogChrome.Create(window, "Iniciar sesión con Microsoft", content, 620, 760);
        window.Closed += (_, _) => done.TrySetCanceled();
        using var registration = cancel.Register(() => window.Dispatcher.BeginInvoke(new Action(() => { done.TrySetCanceled(cancel); window.Close(); })));
        window.Show();
        try
        {
            var userData = Path.Combine(paths.Cache, "microsoft-webview");
            InstallationDataService.RejectLinks(userData);
            var environment = await CoreWebView2Environment.CreateAsync(null, userData);
            if (done.Task.IsCompleted) return await done.Task;
            cancel.ThrowIfCancellationRequested();
            var options = environment.CreateCoreWebView2ControllerOptions(); options.IsInPrivateModeEnabled = true;
            await browser.EnsureCoreWebView2Async(environment, options);
            cancel.ThrowIfCancellationRequested();
            if (done.Task.IsCompleted) return await done.Task;
            browser.CoreWebView2.SourceChanged += (_, _) =>
            {
                origin.Text = Uri.TryCreate(browser.CoreWebView2.Source, UriKind.Absolute, out var page)
                    && page.Scheme == "https" ? "https://" + page.IdnHost + (page.IsDefaultPort ? "" : ":" + page.Port) : "";
                origin.ToolTip = origin.Text;
            };
            browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
            browser.CoreWebView2.Settings.IsWebMessageEnabled = false;
            browser.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;
            browser.CoreWebView2.Settings.IsGeneralAutofillEnabled = false;
            browser.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
            browser.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess && Uri.TryCreate(browser.CoreWebView2.Source, UriKind.Absolute, out var page)
                    && page.Scheme == "https" && page.Host is "login.live.com" or "login.microsoftonline.com" or "account.live.com")
                    PageLoaded?.Invoke();
            };
            browser.CoreWebView2.NavigationStarting += (_, e) =>
            {
                if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var next)) { e.Cancel = true; return; }
                if (IsCallback(next))
                {
                    e.Cancel = true;
                    if (!string.Equals(State(next), state, StringComparison.Ordinal))
                        done.TrySetException(new CryptographicException("Estado de autenticación inválido."));
                    else
                    {
                        var result = checker.GetAuthCodeResult(next);
                        if (!result.IsEmpty) done.TrySetResult(result);
                    }
                }
                else if (next.Scheme != "https") e.Cancel = true;
            };
            browser.CoreWebView2.Navigate(uri.AbsoluteUri);
            return await done.Task.WaitAsync(cancel);
        }
        finally { browser.Dispose(); window.Close(); }
    }
}
