using System.Runtime.InteropServices;
using AppUpdater.Views;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace AppUpdater;

public sealed partial class MainWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    public MainWindow()
    {
        InitializeComponent();
        Title = "Actualizador";

        // La versión sale de <Version> en AppUpdater.csproj
        var version = System.Reflection.Assembly.GetExecutingAssembly()
                          .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                          .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                          .FirstOrDefault()?.InformationalVersion ?? "1.0.0";
        FooterText.Text = $"Versión {version.Split('+')[0]}  ·  Dev. Meinmundy";

        // Barra de título integrada al fondo oscuro
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarArea);
        var tb = AppWindow.TitleBar;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = Colors.White;
        tb.ButtonInactiveForegroundColor = Colors.Gray;
        tb.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF);

        SizeAndCenter();
        RootFrame.Navigate(typeof(HomePage));
    }

    private void SystemButton_Click(object sender, RoutedEventArgs e)
    {
        RootFrame.Navigate(typeof(Views.SystemPage));
    }

    private void SizeAndCenter()
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        double scale = GetDpiForWindow(hwnd) / 96.0;
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;

        int w = Math.Min((int)(1400 * scale), (int)(work.Width * 0.92));
        int h = Math.Min((int)(900 * scale), (int)(work.Height * 0.92));
        AppWindow.MoveAndResize(new RectInt32(
            work.X + (work.Width - w) / 2,
            work.Y + (work.Height - h) / 2,
            w, h));
    }
}
