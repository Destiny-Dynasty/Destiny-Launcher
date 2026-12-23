using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Reflection;
using DestinyLauncher;
using DestinyLauncher.Services;
using DestinyLauncher.Models;

internal static partial class Program
{
    private static async Task AuditDiscord()
    {
        var window = new MainWindow(previewMode: true, dataRoot: Path.Combine(_output, "data", Guid.NewGuid().ToString("N")[..8]))
            { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        window.Show(); await Idle();
        Assert(Get<RadioButton>(window, "StaffButton").Visibility == Visibility.Collapsed, "Staff is absent before Discord authorization");
        Get<Button>(window, "InstallationNav").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        void CheckPrivateContent(Window dialog, bool allowed)
        {
            var text = Descendants<TextBlock>(dialog).Where(t => t.IsVisible).Select(t => t.Text);
            Assert(text.Any(value => value.Contains("Staff", StringComparison.OrdinalIgnoreCase)
                || value.Contains("equipo de Destiny", StringComparison.OrdinalIgnoreCase)
                || value.Contains("edición de equipo", StringComparison.OrdinalIgnoreCase)) == allowed,
                $"{dialog.Title}: restricted content matches verified access ({allowed})");
        }
        void CheckHistory(bool allowed)
        {
            var summary = new LocalSessions.Summary(120, 2, [
                new(Guid.NewGuid(), "", "Destiny Staff", DateTimeOffset.Now, 60, "Completado", 0),
                new(Guid.NewGuid(), "", "Destiny Lite", DateTimeOffset.Now, 60, "Completado", 0)]);
            var history = window.CreateSessionsDialog(summary, "Destiny_Test");
            history.Show();
            history.UpdateLayout();
            CheckPrivateContent(history, allowed);
            Assert(Descendants<TextBlock>(history).Any(t => t.Text == "Destiny Lite"), "Public sessions remain visible");
            history.Close();
        }
        CheckHistory(false);
        var closeOptions = window.Dispatcher.BeginInvoke(new Action(async () =>
        {
            var dialog = Application.Current.Windows.OfType<Window>().Single(w => w.IsVisible && w.Owner == window);
            Assert(dialog.Title == "Acceso con Discord" && Descendants<TextBlock>(dialog).Any(t => t.Text.Contains("Inicia sesión con Discord")), "Installation explains Discord linking in a modal");
            Assert(Descendants<Button>(dialog).Any(b => Equals(b.Content, "Vincular Discord")), "More options exposes the existing Discord link flow");
            await Task.Delay(350);
            CheckPrivateContent(dialog, false);
            Capture(dialog, "installation-more-options");
            Descendants<Button>(dialog).Single(b => Equals(b.Content, "Cancelar")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }));
        Get<Button>(window, "MoreInstallationOptions").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await closeOptions;
        async Task InspectDialog(string control, string file, Action<Window> inspect)
        {
            var result = new TaskCompletionSource();
            _ = window.Dispatcher.BeginInvoke(new Action(async () =>
            {
                var dialog = window.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                try
                {
                    await Task.Delay(380);
                    CheckPrivateContent(dialog, file is "access-granted" or "manager-granted" or "manager-after-revoke" or "launch-denied");
                    Capture(dialog, file);
                    Assert(Descendants<TextBlock>(dialog).All(t => t.ActualHeight < 95),
                        $"{file}: text stays readable in the modal");
                    Assert(Descendants<Button>(dialog).Where(b => b.IsVisible).All(b =>
                        b.TranslatePoint(new Point(0, b.ActualHeight), dialog).Y <= dialog.ActualHeight + 1),
                        $"{file}: all actions fit in the modal");
                    inspect(dialog);
                    result.TrySetResult();
                }
                catch (Exception ex) { result.TrySetException(ex); }
                finally { dialog.Close(); }
            }));
            Get<Button>(window, control).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await result.Task.WaitAsync(TimeSpan.FromSeconds(4));
        }
        void CheckCards(int count, string size)
        {
            var heading = Get<TextBlock>(window, "EditionHeading");
            var manage = Get<Button>(window, "ManageInstallations");
            var access = Get<Button>(window, "MoreInstallationOptions");
            Assert(heading.TranslatePoint(new Point(heading.DesiredSize.Width, 0), window).X <= manage.TranslatePoint(new Point(), window).X
                && access.TranslatePoint(new Point(access.ActualWidth, 0), window).X < window.ActualWidth,
                $"{size}: actions fit next to the heading");
            var panel = Get<Grid>(window, "EditionGrid");
            var cards = new[] { "DestinyButton", "LiteButton", "StaffButton" }.Select(name => Get<RadioButton>(window, name)).Where(card => card.IsVisible).ToArray();
            Assert(cards.Length == count && cards.All(card => card.ActualHeight >= 90 && card.ActualWidth >= 150), $"{size}: authorized variants form {count} readable illustrated cards");
            // Star columns may differ by one physical pixel when the available
            // width is not divisible by the card count and layout rounding is on.
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(panel);
            Assert(cards.All(card => Math.Abs(card.ActualWidth - cards[0].ActualWidth) <= 1 / dpi.DpiScaleX + .01
                && Math.Abs(card.ActualHeight - cards[0].ActualHeight) <= 1 / dpi.DpiScaleY + .01),
                $"{size}: cards retain equal dimensions within one device pixel ({string.Join(", ", cards.Select(card => $"{card.ActualWidth:F2}x{card.ActualHeight:F2}"))})");
            var viewport = Get<Grid>(window, "InstallationContent");
            var bounds = panel.TransformToAncestor(viewport).TransformBounds(new Rect(panel.RenderSize));
            Assert(Math.Abs(bounds.Left + bounds.Width / 2 - viewport.ActualWidth / 2) < 1 && bounds.Left >= -.5 && bounds.Right <= viewport.ActualWidth + .5,
                $"{size}: visible cards fit the viewport and are centered with no reserved Staff gap");
            Assert(cards.All(card => card.Background is System.Windows.Media.ImageBrush { ImageSource: System.Windows.Media.Imaging.BitmapSource { PixelWidth: > 0 } }), $"{size}: each card uses a decoded bundled illustration");
            var details = Get<Border>(window, "InstallationDetails");
            var detailBounds = details.TransformToAncestor(viewport).TransformBounds(new Rect(details.RenderSize));
            Assert(bounds.Top >= -.5 && bounds.Bottom <= detailBounds.Top + .5 && detailBounds.Bottom <= viewport.ActualHeight + .5,
                $"{size}: cards and details fit vertically without overlap or scrolling");
            Assert(cards.All(card => { var b = card.TransformToAncestor(viewport).TransformBounds(new Rect(card.RenderSize)); return b.Top >= -.5 && b.Bottom <= detailBounds.Top + .5; }),
                $"{size}: individual cards remain fully inside their allocated row");
            Assert(!Descendants<ScrollViewer>(Get<Grid>(window, "InstallationView")).Any(), $"{size}: Installation has no scroll container");
        }
        CheckCards(2, "1000x620, no Staff"); Capture(window, "installation-two-cards");
        await InspectDialog("ManageInstallations", "manager-empty", dialog =>
            Assert(!Descendants<Button>(dialog).Any(b => Equals(b.Content, "Desinstalar")), "No removal action for absent editions"));
        window.SetAuditState("2026.0.1-alpha.11", playerName: "Destiny_Test");
        string? opened = null;
        window.OpenDirectory = path => opened = path;
        await InspectDialog("ManageInstallations", "manager", dialog =>
        {
            var buttons = Descendants<Button>(dialog).ToList();
            buttons.Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Abrir carpeta de Destiny")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(opened == window.DataPaths.Instance("destiny"), "Manager opens the selected edition folder");
            _ = dialog.Dispatcher.BeginInvoke(new Action(async () =>
            {
                var confirm = dialog.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                await Task.Delay(380);
                Capture(confirm, "confirm-removal");
                Descendants<Button>(confirm).Single(b => Equals(b.Content, "Cancelar")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            buttons.Single(b => Equals(b.Content, "Desinstalar")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(File.Exists(Path.Combine(opened!, "destiny-installed.json")), "Canceling removal preserves the installed edition");
        });
        window.SetAuditState("2026.0.1-alpha.11", edition: PackEdition.DestinyLite);
        await InspectDialog("ManageInstallations", "manager-two", dialog =>
            Assert(Descendants<TextBlock>(dialog).Any(t => t.Text == "2 instaladas" && t.DesiredSize.Width > 50),
                "Manager counts the installed editions"));
        window.SetAuditState("", edition: PackEdition.DestinyLite);
        window.SetAuditState("");
        Get<RadioButton>(window, "LiteButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        var handler = new DiscordAuditHandler();
        var service = new DiscordLinkService(window.DataPaths, new HttpClient(handler), new Uri("http://127.0.0.1/"));
        await service.LinkAsync(_ => {}, null, CancellationToken.None);
        typeof(MainWindow).GetField("_discord", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, service);
        window.SetAuditState("", playerName: "Destiny_Test", edition: PackEdition.DestinyLite);
        Assert(Get<RadioButton>(window, "StaffButton").Visibility == Visibility.Visible, "Authorized Discord session reveals the Staff selector");
        Get<Button>(window, "InstallationNav").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle(); Capture(window, "staff-installation");
        Assert(Get<RadioButton>(window, "StaffButton").IsVisible, "Staff selector is actually visible inside the Installation page");
        Assert(Get<RadioButton>(window, "LiteButton").IsChecked == true && Get<RadioButton>(window, "StaffButton").IsChecked == false, "Granting Staff preserves the selected modpack");
        Assert(Get<Border>(window, "StaffLock").Visibility == Visibility.Collapsed, "Verified Staff has no lock");
        CheckCards(3, "1000x620, Staff");
        CheckHistory(true);
        await InspectDialog("ManageInstallations", "manager-granted", _ => { });
        await InspectDialog("MoreInstallationOptions", "access-granted", dialog =>
            Assert(Descendants<TextBlock>(dialog).Any(t => t.Text == "Acceso confirmado"), "Staff access confirmed in dialog"));
        foreach (var (width, height) in new[] { (820d, 560d), (680d, 480d) })
        {
            window.Width = width; window.Height = height; await Idle(); CheckCards(3, $"{width}x{height}, Staff");
            var action = Get<Button>(window, "InstallPrimaryButton");
            var actionBounds = action.TransformToAncestor(window).TransformBounds(new Rect(action.RenderSize));
            Assert(actionBounds.Left >= 0 && actionBounds.Right <= window.ActualWidth && actionBounds.Bottom <= window.ActualHeight, $"{width}x{height}: install action remains within the window");
            Capture(window, $"staff-installation-{width}-{height}");
        }
        window.Width = 1000; window.Height = 620; await Idle();
        foreach (var (width, height) in new[] { (1000d, 620d), (820d, 560d), (760d, 500d) })
        {
            window.Width = width; window.Height = height;
            window.SetAuditState("", error: "El modpack no está disponible en el servidor. Vuelve a comprobarlo más tarde.", edition: PackEdition.DestinyStaff);
            await Idle(); CheckCards(3, $"{width}x{height}, Staff with error footer");
            var view = Get<Grid>(window, "InstallationView");
            var footer = Get<Border>(window, "StatusFooter");
            var action = Get<Grid>(window, "InstallationActions");
            var actionBounds = action.TransformToAncestor(window).TransformBounds(new Rect(action.RenderSize));
            var footerBounds = footer.TransformToAncestor(window).TransformBounds(new Rect(footer.RenderSize));
            Assert(footer.IsVisible && actionBounds.Bottom <= footerBounds.Top + .5, $"{width}x{height}: actions fit above the visible error footer");
            Capture(window, $"installation-error-{width}-{height}");
        }
        window.Width = 1000; window.Height = 620; await Idle();
        window.SetAuditState("2026.0.1-alpha.11", edition: PackEdition.DestinyStaff);
        handler.Staff = false;
        await InspectDialog("MoreInstallationOptions", "account-linked", dialog =>
            Assert(Descendants<TextBlock>(dialog).Any(t => t.Text == "Cuenta vinculada"), "Ordinary Discord login is a success"));
        Assert(Get<RadioButton>(window, "StaffButton").Visibility == Visibility.Visible
            && Get<TextBlock>(window, "EditionText").Text == "Destiny Staff", "Installed Staff stays selected after role loss");
        CheckHistory(true);
        await InspectDialog("ManageInstallations", "manager-after-revoke", dialog =>
            Assert(Descendants<TextBlock>(dialog).Any(t => t.Text == "1 instalada")
                && Descendants<Button>(dialog).Any(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Desinstalar Destiny Staff" && b.IsEnabled),
                "Installed Staff can still be removed"));
        CheckCards(3, "Staff revoked"); Capture(window, "installation-after-revoke");
        var badge = Get<Border>(window, "StaffLock");
        var homeLock = Get<System.Windows.Shapes.Path>(window, "HomeStaffLock");
        Assert(badge.IsVisible && !badge.IsHitTestVisible && homeLock.Visibility == Visibility.Visible, "Both selectors show a non-blocking lock");
        Get<RadioButton>(window, "LiteButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        Assert(badge.IsVisible && homeLock.Visibility == Visibility.Collapsed, "Only Staff remains locked after switching to Lite");
        window.Width = 760; window.Height = 500; await Idle(); Capture(window, "staff-lock-compact");
        window.Width = 1000; window.Height = 620;
        Get<RadioButton>(window, "StaffButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
        Assert(homeLock.Visibility == Visibility.Visible, "Locked edition remains selectable");
        await InspectDialog("InstallPrimaryButton", "launch-denied", dialog =>
            Assert(Descendants<TextBlock>(dialog).Any(t => t.Text.Contains("rol necesario")), "Staff launch explains missing permission"));
        new InstallationDataService(window.DataPaths).RemoveInstance(window.DataPaths.Instance("destiny-staff"));
        await InspectDialog("MoreInstallationOptions", "after-removal", _ => { });
        CheckCards(2, "Staff removed");
        Assert(!badge.IsVisible && homeLock.Visibility == Visibility.Collapsed, "No dangling lock after removal");
        CheckHistory(false);
        var offline = new DiscordLinkService(window.DataPaths, new HttpClient(new DiscordOfflineHandler()));
        var dialog = new DiscordLinkDialog(offline, _ => throw new Exception("Offline flow must not open browser"))
            { Owner = window, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        dialog.Show(); await Task.Delay(100); await Idle();
        Assert(Descendants<TextBlock>((DependencyObject)dialog.Content).Any(b => b.Text.Contains("No se pudo contactar")), "Offline link failure is visible in the dialog");
        Assert(Descendants<Button>((DependencyObject)dialog.Content).Any(b => b.Content?.ToString() == "Reintentar" && b.Visibility == Visibility.Visible), "Offline linking offers Retry and can be canceled");
        Capture(dialog, "discord-offline"); dialog.Close(); window.Close();
    }
    private sealed class DiscordOfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => throw new HttpRequestException("Offline fixture");
    }
    private sealed class DiscordAuditHandler : HttpMessageHandler
    {
        internal bool Staff = true;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            object body = request.RequestUri!.AbsolutePath.EndsWith("/link") ? new { id = new string('a', 64) }
                : new { username = "Destiny_Test", staff = Staff, token = new string('b', 64) };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") });
        }
    }
}
