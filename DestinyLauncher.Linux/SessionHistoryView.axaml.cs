using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DestinyLauncher.Linux;

public partial class SessionHistoryView : UserControl
{
    public SessionHistoryView() => InitializeComponent();

    private void Close_Click(object? sender, RoutedEventArgs e) => (TopLevel.GetTopLevel(this) as Window)?.Close();
}
