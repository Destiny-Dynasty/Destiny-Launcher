using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DestinyLauncher.Models;

namespace DestinyLauncher;

public partial class ProfileEditor : UserControl
{
    internal string PlayerName => NameInput.Text.Trim();

    internal ProfileEditor(string current, ImageSource? portrait, bool allowMicrosoft)
    {
        InitializeComponent();
        Provider.Visibility = allowMicrosoft ? Visibility.Visible : Visibility.Collapsed;
        NameInput.Text = current;
        NameInput.TextChanged += (_, _) => Refresh(true);
        Refresh(false);

        void Refresh(bool editing)
        {
            var preview = new ProfilePreview(NameInput.Text, current, editing);
            Save.IsEnabled = preview.Valid;
            Count.Text = $"{NameInput.Text.Length} / {NameInput.MaxLength}";
            PreviewName.Text = preview.DisplayName;
            Portrait.Source = preview.ShowPortrait ? portrait : null;
            Initial.Text = Portrait.Source != null ? "" : preview.Initial;
            Hint.Text = preview.Hint;
            Hint.Foreground = ProfileDialog.ResourceBrush(preview.Error ? "Error" : "Muted");
        }
    }
}
