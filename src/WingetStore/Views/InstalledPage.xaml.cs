using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WingetStore.ViewModels;

namespace WingetStore.Views;

/// <summary>
/// 已安装页：筛选、排序、导出清单与卸载/升级入口。
/// </summary>
public sealed partial class InstalledPage : Page
{
    public InstalledPage()
    {
        ViewModel = App.GetService<InstalledViewModel>();
        InitializeComponent();
    }

    /// <summary>已安装视图模型。</summary>
    public InstalledViewModel ViewModel { get; }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync(false);
    }

    private void OnFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.FilterText = FilterBox.Text;
    }
}
