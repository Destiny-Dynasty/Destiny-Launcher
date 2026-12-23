using System.Windows;
using System.Windows.Controls;
using DestinyLauncher;

internal static partial class Program
{
    private static async Task AuditProfileEditor()
    {
        var main = new MainWindow(previewMode: true, dataRoot: System.IO.Path.Combine(_output, "fixture"))
        {
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000, Top = -32000
        };
        main.Show();
        await Idle();
        var minimize = Descendants<Button>(main).Single(b => Equals(b.ToolTip, "Minimizar"));
        var exit = Descendants<Button>(main).Single(b => Equals(b.ToolTip, "Cerrar"));
        static Border Highlight(Button button) => Descendants<Border>(button).Single(b => b.Background == button.Background);
        var radius = Highlight(minimize).CornerRadius;
        Assert(radius.TopLeft > 0 && Highlight(exit).CornerRadius == radius, "Close and minimize have matching rounded highlights");
        UiMotion.SetHighlight(Highlight(minimize), true);
        UiMotion.SetHighlight(Highlight(exit), true);
        await Task.Delay(300);
        Capture(main, "controles", 3, (StackPanel)exit.Parent);
        main.Close();

        foreach (var provider in new[] { true, false })
        {
            var dialog = new ProfileDialog("Shady0935", provider)
            {
                ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000
            };
            dialog.Show();
            await Task.Delay(400);
            var editor = Descendants<ProfileEditor>(dialog).Single();
            var last = provider ? editor.Microsoft : editor.Save;
            var gap = dialog.ActualHeight - last.TranslatePoint(new Point(0, last.ActualHeight), dialog).Y;
            Capture(dialog, provider ? "perfil" : "local");
            Assert(gap is >= 19 and <= 26, $"Profile bottom margin with Microsoft={provider} is {gap} DIP");
            Assert(editor.Microsoft.IsVisible == provider && editor.Save.IsDefault && editor.Cancel.IsCancel, "Provider visibility and shortcuts");
            if (provider)
            {
                var close = Descendants<Button>(dialog).Single(b => Equals(b.ToolTip, "Cerrar"));
                var layer = Highlight(close);
                Assert(layer.CornerRadius == radius, "Modal close matches the main title bar radius");
                UiMotion.SetHighlight(layer, true);
                Assert(!SystemParameters.ClientAreaAnimation || layer.HasAnimatedProperties, "Close hover animates when motion is enabled");
                await Task.Delay(260);
                Assert(layer.Opacity == 1, "Hover settles at full strength");
                Capture(dialog, "hover");
                UiMotion.SetHighlight(layer, false);
                await Task.Delay(300);
                Assert(layer.Opacity == 0, "Close highlight fades out completely");
            }
            var h = dialog.ActualHeight;
            editor.NameInput.Text = "bad name!";
            await Idle();
            Assert(!editor.Save.IsEnabled && dialog.ActualHeight == h, "Invalid name keeps the form stable");
            if (provider) Capture(dialog, "error");
            editor.NameInput.Text = "MMMMMMMMMMMMMMMM";
            await Idle();
            Assert(editor.Save.IsEnabled && editor.PreviewName.Text == editor.NameInput.Text && editor.Count.Text == "16 / 16", "Maximum length preview");
            if (provider) Capture(dialog, "long");
            dialog.Close();
        }
    }
}
