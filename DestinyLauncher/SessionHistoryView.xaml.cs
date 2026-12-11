using System.Windows;
using System.Windows.Controls;
using DestinyLauncher.Models;
using DestinyLauncher.Services;

namespace DestinyLauncher;

public partial class SessionHistoryView : UserControl
{
    internal SessionHistoryView(LocalSessions.Summary summary, string? player)
    {
        InitializeComponent();
        DataContext = new SessionHistoryPresentation(summary, player);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();
}
