using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WingetStore.ViewModels;

namespace WingetStore.Views;

/// <summary>
/// 更新页：可升级列表、单项升级与批量升级。
/// </summary>
public sealed partial class UpdatesPage : Page
{
    public UpdatesPage()
    {
        ViewModel = App.GetService<UpdatesViewModel>();
        InitializeComponent();
    }

    /// <summary>更新视图模型。</summary>
    public UpdatesViewModel ViewModel { get; }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        // 重新计算可升级项，升级完成后返回本页不应再看到旧条目。
        await ViewModel.LoadAsync(true);
    }
}
