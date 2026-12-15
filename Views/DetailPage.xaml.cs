using AppUpdater.Models;
using AppUpdater.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace AppUpdater.Views;

public sealed partial class DetailPage : Page
{
    public AppItem Item { get; private set; } = null!;

    public DetailPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Item = (AppItem)e.Parameter;
        Bindings.Update();
        await AppStore.LoadDetailsAsync(Item);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }

    private async void Update_Click(object sender, RoutedEventArgs e) => await AppStore.UpgradeAsync(Item);

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        AppStore.Skip(Item);
        if (Frame.CanGoBack) Frame.GoBack();
    }
}
