using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static DestinyLauncher.ProfileDialog;

namespace DestinyLauncher;

internal static class InstallationUi
{
    internal const string Folders = "M2 7V5Q2 3 4 3H9L12 6H20Q22 6 22 8V10 M2 10H22L20 20Q20 21 18 21H5Q3 21 3 19Z";
    internal const string Shield = "M12 2L21 5V11Q21 18 12 22Q3 18 3 11V5ZM8 12L11 15L16 9";
    internal const string Bin = "M3 6H21M9 6V3H15V6M5 6L6 21H18L19 6M10 10V17M14 10V17";

    internal static TextBlock Label(string text, string color = "Muted", double size = 13) => new()
    {
        Text = text, Foreground = ResourceBrush(color), FontSize = size, TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };

    internal static StackPanel Actions(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in buttons)
        {
            if (panel.Children.Count > 0) button.Margin = new Thickness(10, 0, 0, 0);
            panel.Children.Add(button);
        }
        return panel;
    }

    internal static void Frame(Window dialog, string title, FrameworkElement content, double width, string glyph)
    {
        var viewport = new ScrollViewer { Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = content };
        dialog.MaxHeight = SystemParameters.WorkArea.Height - 24;
        DialogChrome.Create(dialog, title, viewport, width, dialog.MaxHeight, glyph);
        // Measure at the final width before the first layout of the scroll viewport.
        var frame = (FrameworkElement)dialog.Content;
        frame.Measure(new Size(dialog.Width, double.PositiveInfinity));
        dialog.Height = Math.Min(dialog.MaxHeight, Math.Ceiling(frame.DesiredSize.Height));
        dialog.SizeToContent = SizeToContent.Height;
    }

    internal static Border Panel(UIElement content) => new()
    {
        Padding = new Thickness(16, 12, 16, 12), BorderBrush = ResourceBrush("Line"), BorderThickness = new Thickness(1),
        Background = new SolidColorBrush(Color.FromArgb(155, 14, 17, 24)), CornerRadius = new CornerRadius(10), Child = content
    };

    internal static Button RemoveButton(string label)
    {
        var button = DialogButton(label, false);
        button.Foreground = ResourceBrush("Error");
        button.Background = new SolidColorBrush(Color.FromArgb(34, 204, 76, 67));
        button.BorderBrush = new SolidColorBrush(Color.FromArgb(112, 186, 105, 94));
        return button;
    }

    internal static bool ConfirmRemoval(Window owner, string name, ImageSource icon, string gameDirectory, bool shared)
    {
        var dialog = new Window { Owner = owner };
        var body = new StackPanel { Margin = new Thickness(26, 20, 26, 24) };
        var summary = new DockPanel();
        summary.Children.Add(new Image { Source = icon, Width = 52, Height = 52, Margin = new Thickness(0, 0, 16, 0) });
        summary.Children.Add(Label(shared
            ? $"Se eliminarán los mods y la configuración de {name}."
            : $"Se eliminará la carpeta de {name} con sus mods, datos de instalación y configuración.", "Ink", 14));
        body.Children.Add(summary);
        var safe = new StackPanel();
        safe.Children.Add(Label("Se conservan tus mundos, capturas y datos compartidos", "Success"));
        var path = Label(gameDirectory, "Muted", 12);
        path.Margin = new Thickness(0, 6, 0, 0);
        safe.Children.Add(path);
        var panel = Panel(safe);
        panel.Margin = new Thickness(0, 18, 0, 20);
        body.Children.Add(panel);
        var cancel = DialogButton("Cancelar", false);
        cancel.Click += (_, _) => dialog.Close();
        var remove = RemoveButton("Desinstalar");
        remove.Click += (_, _) => dialog.DialogResult = true;
        body.Children.Add(Actions(cancel, remove));
        Frame(dialog, $"Desinstalar {name}", body, 514, Bin);
        dialog.Loaded += (_, _) => cancel.Focus();
        return dialog.ShowDialog() == true;
    }
}
