using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DestinyLauncher;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

internal static partial class Program
{
    private static async Task CaptureLauncherFeatures()
    {
        var owner = new MainWindow(previewMode: true, dataRoot: System.IO.Path.Combine(_output, "fixture"))
        { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        owner.Show();
        await Idle();
        owner.OpenSection(LauncherSection.Settings);
        await Task.Delay(300);
        Assert(Get<ContentControl>(owner, "SettingsPageHost").IsVisible, "Settings deep link opens the settings page");
        Descendants<RadioButton>(owner).Single(r =>
            System.Windows.Automation.AutomationProperties.GetAutomationId(r) == "AccountsSection").IsChecked = true;
        await Idle();
        var presenceToggle = Descendants<CheckBox>(owner).Single(toggle =>
            System.Windows.Automation.AutomationProperties.GetName(toggle) == "Discord Rich Presence");
        var presenceRow = (Grid)VisualTreeHelper.GetParent(presenceToggle);
        var presenceCard = (Border)VisualTreeHelper.GetParent(presenceRow);
        Assert(presenceCard.Padding.Top == presenceCard.Padding.Bottom && presenceRow.Margin.Top == presenceRow.Margin.Bottom,
            "Rich Presence card has symmetric vertical spacing");
        Capture(owner, "windows-presence-settings");
        owner.OpenSection(LauncherSection.Home);
        owner.PreviewLaunchDownload();
        await Task.Delay(300);
        var footer = Get<Border>(owner, "StatusFooter");
        var steps = Get<ItemsControl>(owner, "LaunchStepRows");
        var rowHighlights = Descendants<Grid>(steps).Where(row => row.Name == "ActiveStepBackground").ToArray();
        Assert(rowHighlights.Length == 3 && !rowHighlights[0].IsVisible && rowHighlights[1].IsVisible && !rowHighlights[2].IsVisible,
            "Only the current download step is highlighted in the rendered timeline");
        foreach (var scale in new[] { 1d, 1.25, 1.5, 1.75, 2 })
        {
            var sample = new StackPanel { UseLayoutRounding = true };
            foreach (var item in steps.Items)
                sample.Children.Add(new ContentPresenter { ContentTemplate = steps.ItemTemplate, Content = item });
            VisualTreeHelper.SetRootDpi(sample, new DpiScale(scale, scale));
            sample.Measure(new Size(683, 81));
            sample.Arrange(new Rect(0, 0, 683, 81));
            await Idle();
            sample.UpdateLayout();
            AssertDownloadMarkerCenters(sample, $"at {scale:P0} layout scaling");
        }
        Assert(Get<TextBlock>(owner, "StagePercent") is { IsVisible: true, Text: "40 %" },
            "Download percentage reflects only the measurable step");
        Capture(owner, "windows-download");
        Capture(owner, "windows-download-panel", 1.5, footer);
        Capture(owner, "windows-download-panel-125", 1.25, footer);
        owner.Width = 760;
        owner.Height = 500;
        await Idle();
        var footerBounds = footer.TransformToAncestor(owner).TransformBounds(new Rect(footer.RenderSize));
        Assert(footerBounds.Bottom <= owner.ActualHeight && rowHighlights[1].IsVisible,
            "The complete download panel fits the compact launcher");
        AssertDownloadMarkerCenters(steps, "in the compact launcher");
        Capture(owner, "windows-download-compact");
        owner.EndAuditProgress();
        owner.Width = 1000;
        owner.Height = 620;
        var emblems = new List<ImageSource>();
        foreach (var edition in new[] { PackEdition.Destiny, PackEdition.DestinyLite, PackEdition.DestinyStaff })
        {
            owner.SetAuditState("", edition: edition);
            await Idle();
            var icon = Get<Image>(owner, "EditionArtwork");
            Assert(icon.Source is System.Windows.Media.Imaging.BitmapSource { PixelWidth: > 0 } && !emblems.Contains(icon.Source),
                $"{edition} displays its own decoded emblem");
            emblems.Add(icon.Source);
            Capture(owner, $"home-{edition}", 1.5, Get<Button>(owner, "ManageInstallationButton"));
        }
        owner.SetAuditState("");
        var now = DateTimeOffset.Now;
        var summary = new LocalSessions.Summary(8750, 5, [
            new(Guid.NewGuid(), "", "Destiny", now.AddHours(-1), 3550, "Completado", 0),
            new(Guid.NewGuid(), "", "Destiny Lite", now.AddDays(-1), 5200, "Completado", 0),
            new(Guid.NewGuid(), "", "Destiny Staff", now.AddDays(-2), 12, "Error de arranque", 1)]);
        var dialog = owner.CreateSessionsDialog(summary, "Jugador");
        dialog.Show();
        await Task.Delay(350);
        var historyTexts = Descendants<TextBlock>(dialog).Where(text => text.IsVisible).Select(text => text.Text).ToArray();
        Assert(historyTexts.Contains("2 h 25 min") && historyTexts.Contains("Sesiones iniciadas")
            && historyTexts.Contains("59 min 10 s") && historyTexts.Contains("Error de arranque (1)"), "Session summary and row results render independently");
        Assert(Descendants<Image>(dialog).Where(i => i.DataContext is SessionHistoryRow)
            .Select(i => i.Source).SequenceEqual(emblems), "History uses the same emblem as Home for each edition");
        Capture(dialog, "windows-sessions");
        Capture(dialog, "windows-sessions-150", 1.5);
        dialog.Close();

        var longHistory = summary with { History = Enumerable.Range(0, 12).Select(index =>
            summary.History[index % 3] with { Started = now.AddDays(-index) }).ToArray() };
        var compact = owner.CreateSessionsDialog(longHistory, "Jugador");
        compact.Width = 630;
        compact.Height = 458;
        compact.Show();
        await Task.Delay(350);
        var scroll = Descendants<SessionHistoryView>(compact).Select(view => (ScrollViewer)view.FindName("SessionScroll")).Single();
        var close = Descendants<Button>(compact).Single(button => button.IsDefault);
        var closeBounds = close.TransformToAncestor(compact).TransformBounds(new Rect(close.RenderSize));
        Assert(scroll.ExtentHeight > scroll.ViewportHeight && scroll.ViewportHeight > 0 && closeBounds.Bottom <= compact.ActualHeight,
            "Long histories scroll in compact mode while Close stays in view");
        Capture(compact, "windows-sessions-compact");
        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(!compact.IsVisible, "The session history closes from its action button");

        var empty = owner.CreateSessionsDialog(new LocalSessions.Summary(0, 0, []), null);
        empty.Show();
        await Task.Delay(350);
        Assert(Descendants<TextBlock>(empty).Any(text => text.IsVisible && text.Text.StartsWith("Todavía no hay sesiones")),
            "The empty history explains where the user's sessions will appear");
        empty.Close();
        owner.Close();
    }

    private static void AssertDownloadMarkerCenters(FrameworkElement steps, string layout)
    {
        var rings = Descendants<Ellipse>(steps).Where(ring => ring.Name == "StepRing").ToArray();
        var glyphs = Descendants<System.Windows.Shapes.Path>(steps).Where(glyph => glyph.Name == "StepGlyph").ToArray();
        Assert(rings.Length == 3 && glyphs.Length == 3, $"All download markers render {layout}");
        for (var index = 0; index < 2; index++)
        {
            var ring = rings[index];
            var glyph = glyphs[index];
            var bounds = glyph.RenderedGeometry.Bounds;
            var ringCenter = ring.TranslatePoint(new Point(ring.ActualWidth / 2, ring.ActualHeight / 2), steps);
            var glyphCenter = glyph.TranslatePoint(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2), steps);
            Assert((ringCenter - glyphCenter).Length < .05,
                $"Download step {index + 1} glyph is centered in its ring {layout} (ring {ringCenter}, glyph {glyphCenter})");
        }
    }
}
