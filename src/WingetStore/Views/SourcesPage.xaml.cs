using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WingetStore.ViewModels;

namespace WingetStore.Views;

/// <summary>
/// 源管理页：新增、刷新与删除 winget 源。
/// </summary>
public sealed partial class SourcesPage : Page
{
    public SourcesPage()
    {
        ViewModel = App.GetService<SourcesViewModel>();
        InitializeComponent();
    }

    /// <summary>源管理视图模型。</summary>
    public SourcesViewModel ViewModel { get; }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync(false);
    }
}
