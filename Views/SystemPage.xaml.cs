using AppUpdater.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AppUpdater.Views;

public sealed partial class SystemPage : Page
{
    private static readonly SolidColorBrush Muted = new(Microsoft.UI.Colors.Gray);

    public SystemPage()
    {
        InitializeComponent();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
        else Frame.Navigate(typeof(HomePage));
    }

    // ---------------- Windows Update ----------------

    private async void WuScan_Click(object sender, RoutedEventArgs e)
    {
        SetWuBusy(true);
        WuList.Children.Clear();
        WuStatus.Text = "Buscando actualizaciones de Windows… (puede tardar varios minutos)";
        try
        {
            var list = await WindowsUpdateService.SearchAsync();
            if (list.Count == 0)
            {
                WuStatus.Text = "Windows está al día.";
            }
            else
            {
                WuStatus.Text = $"{list.Count} actualizaciones disponibles:";
                foreach (var u in list)
                {
                    var kb = string.IsNullOrWhiteSpace(u.Kb) ? "" : $"  (KB{u.Kb})";
                    WuList.Children.Add(new TextBlock
                    {
                        Text = $"•  {u.Title}{kb}  ·  {u.SizeMB:0.#} MB",
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = Muted
                    });
                }
                WuInstallButton.IsEnabled = true;
            }
        }
        catch (Exception ex)
        {
            WuStatus.Text = "No se pudo buscar actualizaciones: " + ex.Message;
        }
        finally
        {
            WuScanButton.IsEnabled = true;
        }
    }

    private async void WuInstall_Click(object sender, RoutedEventArgs e)
    {
        SetWuBusy(true);
        WuStatus.Text = "Descargando e instalando actualizaciones… no cierres la app.";
        try
        {
            var result = await WindowsUpdateService.InstallAllAsync();
            WuStatus.Text = result.Message + (result.RebootRequired ? " Se requiere reiniciar el equipo." : "");
            if (result.Success) WuList.Children.Clear();
        }
        catch (Exception ex)
        {
            WuStatus.Text = "Falló la instalación: " + ex.Message;
        }
        finally
        {
            WuScanButton.IsEnabled = true;
            WuInstallButton.IsEnabled = false;
        }
    }

    private void SetWuBusy(bool busy)
    {
        WuScanButton.IsEnabled = !busy;
        WuInstallButton.IsEnabled = false;
    }

}
