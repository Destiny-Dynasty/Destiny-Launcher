using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DestinyLauncher.Services;
using static DestinyLauncher.ProfileDialog;
using static DestinyLauncher.InstallationUi;

namespace DestinyLauncher;

internal sealed class DiscordLinkDialog : Window
{
    internal DiscordLinkDialog(DiscordLinkService service, Action<Uri> openBrowser,
        Func<Task<bool>>? checkAccess = null, bool preview = false)
    {
        var cancel = new CancellationTokenSource();
        var token = cancel.Token;
        var body = new StackPanel { Margin = new Thickness(24, 18, 24, 22) };
        var artwork = new ImageBrush(new BitmapImage(new Uri("pack://application:,,,/DestinyLauncher;component/Assets/Modpacks/destiny-v1.jpg")))
            { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center };
        var banner = new Border { Height = 100, CornerRadius = new CornerRadius(10), Background = artwork };
        var hero = new Border { CornerRadius = banner.CornerRadius, Padding = new Thickness(20, 0, 20, 0),
            Background = new LinearGradientBrush(Color.FromArgb(246, 13, 16, 23), Color.FromArgb(35, 13, 16, 23), 0) };
        var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var category = Label("COMUNIDAD", "GoldLetter", 11);
        category.FontWeight = FontWeights.SemiBold;
        caption.Children.Add(category);
        var name = Label("Destiny Dynasty", "Ink", 25);
        name.FontFamily = new FontFamily("Georgia");
        name.Margin = new Thickness(0, 4, 0, 0);
        caption.Children.Add(name);
        hero.Child = caption;
        banner.Child = hero;
        body.Children.Add(banner);

        var line = new DockPanel { Margin = new Thickness(0, 19, 0, 7) };
        line.Children.Add(new System.Windows.Shapes.Path { Data = IconGlyphs.Discord, Stretch = Stretch.Uniform,
            Width = 21, Height = 18, Margin = new Thickness(0, 0, 9, 0), Fill = new SolidColorBrush(Color.FromRgb(175, 187, 255)) });
        var title = Label("", "Ink", 16);
        title.FontWeight = FontWeights.SemiBold;
        line.Children.Add(title);
        body.Children.Add(line);
        var status = Label("");
        status.LineHeight = 20;
        status.Margin = new Thickness(0, 0, 0, 21);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        body.Children.Add(status);
        var close = DialogButton("Cancelar", false);
        close.Click += (_, _) => Close();
        var action = DialogButton("Vincular Discord", true);
        body.Children.Add(Actions(close, action));
        InstallationUi.Frame(this, checkAccess is null ? "Vincular Discord" : "Acceso con Discord", body, 488, Shield);

        void Prompt()
        {
            title.Text = "Vincula tu cuenta";
            status.Text = "Inicia sesión con Discord para acceder a más opciones. La vinculación se completa en tu navegador.";
            close.Content = "Cancelar";
            action.Content = "Vincular Discord";
            action.Visibility = Visibility.Visible;
        }

        void ShowAccess(DiscordAccess access)
        {
            if (access.Staff)
            {
                artwork.ImageSource = new BitmapImage(new Uri("pack://application:,,,/DestinyLauncher;component/Assets/Modpacks/staff-v1.jpg"));
                category.Text = "EDICIÓN DE EQUIPO";
                name.Text = "Destiny Staff";
            }
            title.Text = access.Staff ? "Acceso confirmado" : "Cuenta vinculada";
            title.Foreground = ResourceBrush("Success");
            status.Text = access.Staff
                ? $"La cuenta {access.Username} tiene acceso. Ya puedes elegir Destiny Staff en Instalación."
                : $"Has iniciado sesión con {access.Username}. Puedes gestionar tu vinculación con Discord en Ajustes.";
            close.Content = "Cerrar";
            action.Content = "Actualizar";
            action.Visibility = access.Staff ? Visibility.Collapsed : Visibility.Visible;
        }

        async Task Connect()
        {
            if (preview && !service.IsLinked)
            {
                status.Text = "Vinculación desactivada en la vista de prueba.";
                return;
            }
            var checking = service.IsLinked && checkAccess is not null;
            title.Foreground = ResourceBrush("Ink");
            title.Text = checking ? "Comprobando tu cuenta…" : "Conectando con Discord…";
            status.Text = checking ? "Verificando tu sesión de Discord." : "Se abrirá tu navegador para autorizar la vinculación.";
            status.Foreground = ResourceBrush("Muted");
            close.Content = "Cancelar";
            action.Visibility = Visibility.Collapsed;
            var pending = true;
            try
            {
                if (checking)
                {
                    await checkAccess!();
                    if (token.IsCancellationRequested) return;
                    if (!service.IsLinked) { Prompt(); return; }
                    if (service.Access is null) throw new System.Net.Http.HttpRequestException();
                    ShowAccess(service.Access);
                    return;
                }
                var progress = new Progress<string>(text =>
                {
                    if (!pending || token.IsCancellationRequested) return;
                    title.Text = text;
                    status.Text = "Termina la vinculación en tu navegador. Esta ventana se actualizará automáticamente.";
                });
                var access = await service.LinkAsync(openBrowser, progress, token);
                if (token.IsCancellationRequested) return;
                if (checkAccess is null) DialogResult = true;
                else ShowAccess(access);
            }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) return;
                title.Text = "Discord no disponible";
                status.Text = DiscordLinkService.FriendlyError(error);
                status.Foreground = ResourceBrush("Error");
                action.Content = "Reintentar";
                action.Visibility = Visibility.Visible;
            }
            finally { pending = false; }
        }

        Prompt();
        Loaded += async (_, _) =>
        {
            if (checkAccess is null || service.IsLinked) await Connect();
        };
        action.Click += async (_, _) => await Connect();
        Closed += (_, _) => { cancel.Cancel(); cancel.Dispose(); };
    }
}
