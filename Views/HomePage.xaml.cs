using System.Collections.ObjectModel;
using System.Numerics;
using AppUpdater.Models;
using AppUpdater.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI;

namespace AppUpdater.Views;

public sealed partial class HomePage : Page
{
    public ObservableCollection<AppItem> Updates => AppStore.Updates;
    public ObservableCollection<AppItem> UpToDate => AppStore.UpToDate;
    public ObservableCollection<AppItem> Filtered { get; } = new();

    private bool _showInstalled;
    private bool _updatingAll;

    private static readonly SolidColorBrush TabActiveBg = new(Color.FromArgb(255, 0xF5, 0xF5, 0xF7));
    private static readonly SolidColorBrush TabActiveFg = new(Color.FromArgb(255, 0x0A, 0x0A, 0x0F));
    private static readonly SolidColorBrush TabIdleBg = new(Colors.Transparent);
    private static readonly SolidColorBrush TabIdleFg = new(Color.FromArgb(255, 0xA1, 0xA1, 0xAA));

    public HomePage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        AppStore.Changed += Refresh;
        Loaded += OnLoaded;
        SetTabs();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!AppStore.IsLoaded && !AppStore.IsLoading) await ScanAsync();
        else Refresh();
    }

    private async Task ScanAsync()
    {
        LoadingPanel.Visibility = Visibility.Visible;
        UpdatesPanel.Visibility = Visibility.Collapsed;
        InstalledPanel.Visibility = Visibility.Collapsed;
        ScanInfo.Text = "BUSCANDO APPS INSTALADAS…";
        HeaderTitle.Text = "Un momento…";
        RescanButton.IsEnabled = false;
        UpdateAllButton.Visibility = Visibility.Collapsed;

        try
        {
            await AppStore.RefreshAsync();
        }
        catch (Exception ex)
        {
            LoadingPanel.Visibility = Visibility.Collapsed;
            HeaderTitle.Text = "No se pudo consultar winget";
            ScanInfo.Text = ex.Message.ToUpperInvariant();
            RescanButton.IsEnabled = true;
            return;
        }
        Refresh();
    }

    private void Refresh()
    {
        if (!AppStore.IsLoaded) return;

        LoadingPanel.Visibility = Visibility.Collapsed;
        int n = Updates.Count;

        HeaderTitle.Text = _showInstalled
            ? $"{AppStore.All.Count} apps instaladas"
            : n switch
            {
                0 => "Todo está al día",
                1 => "1 actualización disponible",
                _ => $"{n} actualizaciones disponibles"
            };
        ScanInfo.Text = $"ESCANEADO {Ago(AppStore.LastScan)} · {AppStore.All.Count} APPS INSTALADAS";

        RescanButton.IsEnabled = !_updatingAll;
        UpdateAllButton.Visibility = !_showInstalled && n > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateAllButton.IsEnabled = !_updatingAll;
        UpdateAllButton.Content = _updatingAll ? "Actualizando…" : "Actualizar todo";

        UpdatesPanel.Visibility = _showInstalled ? Visibility.Collapsed : Visibility.Visible;
        InstalledPanel.Visibility = _showInstalled ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpToDateHeader.Visibility = UpToDate.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        ApplyFilter();
        SetTabs();
    }

    private static string Ago(DateTime? t)
    {
        if (t is null) return "";
        var m = (int)(DateTime.Now - t.Value).TotalMinutes;
        return m switch
        {
            < 1 => "HACE UN MOMENTO",
            1 => "HACE 1 MIN",
            < 60 => $"HACE {m} MIN",
            _ => $"A LAS {t.Value:HH:mm}"
        };
    }

    private void SetTabs()
    {
        TabUpdates.Background = _showInstalled ? TabIdleBg : TabActiveBg;
        TabUpdates.Foreground = _showInstalled ? TabIdleFg : TabActiveFg;
        TabInstalled.Background = _showInstalled ? TabActiveBg : TabIdleBg;
        TabInstalled.Foreground = _showInstalled ? TabActiveFg : TabIdleFg;
    }

    private void ApplyFilter()
    {
        var q = SearchBox.Text?.Trim() ?? "";
        Filtered.Clear();
        foreach (var a in AppStore.All)
            if (q.Length == 0 || a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                              || a.Id.Contains(q, StringComparison.OrdinalIgnoreCase))
                Filtered.Add(a);
    }

    // ---------- Eventos ----------

    private void TabUpdates_Click(object sender, RoutedEventArgs e) { _showInstalled = false; Refresh(); }
    private void TabInstalled_Click(object sender, RoutedEventArgs e) { _showInstalled = true; Refresh(); }

    private async void Rescan_Click(object sender, RoutedEventArgs e) => await ScanAsync();

    private async void UpdateAll_Click(object sender, RoutedEventArgs e)
    {
        _updatingAll = true;
        Refresh();
        foreach (var a in Updates.ToList())
            await AppStore.UpgradeAsync(a);
        _updatingAll = false;
        Refresh();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void Card_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: AppItem app })
            Frame.Navigate(typeof(DetailPage), app, new DrillInNavigationTransitionInfo());
    }

    // Efecto "levantar" de Apple TV: escala + sombra al pasar el mouse o con foco de teclado
    private static void Lift(object sender, bool on)
    {
        if (sender is not UIElement u) return;
        u.Scale = on ? new Vector3(1.05f, 1.05f, 1f) : Vector3.One;
        u.Translation = on ? new Vector3(0, 0, 32) : Vector3.Zero;
        Canvas.SetZIndex(u, on ? 10 : 0);
    }

    private void Card_PointerEntered(object sender, PointerRoutedEventArgs e) => Lift(sender, true);
    private void Card_PointerExited(object sender, PointerRoutedEventArgs e) => Lift(sender, false);
    private void Card_GotFocus(object sender, RoutedEventArgs e) => Lift(sender, true);
    private void Card_LostFocus(object sender, RoutedEventArgs e) => Lift(sender, false);

    private void Card_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is UIElement u)
            u.CenterPoint = new Vector3((float)e.NewSize.Width / 2, (float)e.NewSize.Height / 2, 0);
    }
}
