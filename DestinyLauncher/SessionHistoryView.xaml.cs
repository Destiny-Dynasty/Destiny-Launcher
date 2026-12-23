using System.Windows;
using System.Windows.Controls;
using DestinyLauncher.Models;

namespace DestinyLauncher;

public partial class SessionHistoryView : UserControl
{
    internal SessionHistoryView(SessionHistoryPresentation presentation)
    {
        InitializeComponent();
        DataContext = presentation;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Window.GetWindow(this)?.Close();
}
