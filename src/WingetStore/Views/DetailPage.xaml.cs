using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WingetStore.Services;
using WingetStore.ViewModels;

namespace WingetStore.Views;

/// <summary>
/// 详情页：展示包信息、版本选择与安装/升级/卸载入口。
/// </summary>
public sealed partial class DetailPage : Page
{
    private object? _parameter;

    public DetailPage()
    {
        ViewModel = App.GetService<DetailViewModel>();
        InitializeComponent();
    }

    /// <summary>详情视图模型。</summary>
    public DetailViewModel ViewModel { get; }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _parameter = e.Parameter;
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.InitializeAsync(_parameter);
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        var navigation = App.GetService<INavigationService>();
        if (!navigation.GoBack())
        {
            navigation.NavigateTo("home");
        }
    }
}
