using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WingetStore.ViewModels;

namespace WingetStore.Views;

/// <summary>
/// 首页：推荐分类、骨架屏与空态重试。
/// </summary>
public sealed partial class HomePage : Page
{
    public HomePage()
    {
        ViewModel = App.GetService<HomeViewModel>();
        InitializeComponent();
    }

    /// <summary>首页视图模型。</summary>
    public HomeViewModel ViewModel { get; }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Categories.Count == 0)
        {
            await ViewModel.LoadAsync();
        }
    }

    private void OnHomeSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var keyword = args.QueryText?.Trim();
        if (string.IsNullOrEmpty(keyword))
        {
            return;
        }

        ViewModel.SearchText = keyword;
        ViewModel.SearchCommand.Execute(null);
    }
}
