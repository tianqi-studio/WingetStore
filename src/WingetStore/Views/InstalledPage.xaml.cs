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
        // 页面每次导航都会重建，强制刷新一次，避免刚完成的任务在列表里看不到变化。
        await ViewModel.LoadAsync(true);
    }

    private void OnFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.FilterText = FilterBox.Text;
    }
}
