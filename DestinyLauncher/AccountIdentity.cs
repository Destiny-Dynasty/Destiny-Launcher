using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DestinyLauncher.Services;

namespace DestinyLauncher;

// Shared by the account list and popup. Each realized row loads only while visible.
internal sealed class AccountIdentity : Grid
{
    internal static readonly DependencyProperty HeadServiceProperty = DependencyProperty.RegisterAttached(
        "HeadService", typeof(PlayerHeadService), typeof(AccountIdentity),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    private readonly Image _head;
    private readonly TextBlock _initial;
    private readonly TextBlock _name;
    private readonly ContentControl _accountType;
    private string Username => DataContext switch { AccountRow row => row.Name, string name => name, _ => "" };
    private CancellationTokenSource? _request;
    public AccountIdentity()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(51) });
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var avatar = new Border { Width = 39, Height = 39, HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(32, 29, 27)), BorderBrush = ProfileDialog.ResourceBrush("GoldDim"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(3) };
        var layers = new Grid();
        _initial = new TextBlock { Foreground = ProfileDialog.ResourceBrush("GoldLetter"), FontSize = 19, FontFamily = new FontFamily("Georgia"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _head = new Image { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_head, "AccountHeadImage");
        RenderOptions.SetBitmapScalingMode(_head, BitmapScalingMode.NearestNeighbor);
        layers.Children.Add(_initial); layers.Children.Add(_head); avatar.Child = layers; Children.Add(avatar);
        var detail = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _name = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
        _accountType = new ContentControl { Margin = new Thickness(0, 2, 0, 0), Focusable = false };
        detail.Children.Add(_name);
        detail.Children.Add(_accountType);
        SetColumn(detail, 1); Children.Add(detail);
        var active = new Border { Background = new SolidColorBrush(Color.FromArgb(24, 125, 223, 175)),
            Padding = new Thickness(10, 4, 10, 4), CornerRadius = new CornerRadius(12),
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "En uso", Foreground = ProfileDialog.ResourceBrush("Success"), FontSize = 11 } };
        SetColumn(active, 2); Children.Add(active);
        DataContextChanged += async (_, _) =>
        {
            CancelRequest();
            _name.Text = Username;
            var premium = DataContext is AccountRow { IsMicrosoft: true };
            _accountType.Content = premium ? MicrosoftBrand.Label("Microsoft", 11, 14)
                : new TextBlock { Text = "Cuenta local", Foreground = ProfileDialog.ResourceBrush("Muted"), FontSize = 11 };
            active.Visibility = DataContext is AccountRow { Active: true } ? Visibility.Visible : Visibility.Collapsed;
            _initial.Text = _name.Text.Length > 0 ? _name.Text[..1].ToUpperInvariant() : "D";
            _head.Source = null; _head.Visibility = Visibility.Collapsed; _initial.Visibility = Visibility.Visible;
            if (IsLoaded) await LoadHeadAsync();
        };
        Loaded += async (_, _) => await LoadHeadAsync();
        Unloaded += (_, _) => { CancelRequest(); _head.Source = null; _initial.Visibility = Visibility.Visible; };
    }
    internal async Task LoadHeadAsync()
    {
        CancelRequest();
        if (GetValue(HeadServiceProperty) is not PlayerHeadService service || string.IsNullOrEmpty(Username)) return;
        var name = Username;
        _request = new CancellationTokenSource();
        var token = _request.Token;
        try
        {
            void Display(ImageSource? image)
            {
                if (image is null || token.IsCancellationRequested || !string.Equals(Username, name, StringComparison.Ordinal)) return;
                _head.Source = image; _head.Visibility = Visibility.Visible; _initial.Visibility = Visibility.Collapsed;
            }
            Display(await service.GetCachedHeadAsync(name, token));
            Display(await service.GetHeadAsync(name, token));
        }
        catch (OperationCanceledException) { }
        catch { /* Keep the cached head or initial; portraits never block account actions. */ }
    }
    private void CancelRequest() { _request?.Cancel(); _request?.Dispose(); _request = null; }
}
