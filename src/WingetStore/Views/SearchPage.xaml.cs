using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WingetStore.ViewModels;

namespace WingetStore.Views;

/// <summary>
/// 搜索页：防抖输入、源筛选、热门关键词与结果列表。
/// </summary>
public sealed partial class SearchPage : Page
{
    private object? _parameter;

    public SearchPage()
    {
        ViewModel = App.GetService<SearchViewModel>();
        InitializeComponent();
    }

    /// <summary>搜索视图模型。</summary>
    public SearchViewModel ViewModel { get; }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _parameter = e.Parameter;
    }

    private async void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.InitializeAsync(_parameter);
        SearchBox.Text = ViewModel.SearchText;
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }

        ViewModel.SearchText = sender.Text;
    }

    private void OnSearchQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var keyword = args.QueryText?.Trim();
        if (string.IsNullOrEmpty(keyword))
        {
            return;
        }

        ViewModel.SearchText = keyword;
        ViewModel.UseKeywordCommand.Execute(keyword);
    }

    private void OnKeywordClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string keyword })
        {
            ViewModel.UseKeywordCommand.Execute(keyword);
            SearchBox.Text = keyword;
        }
    }
}
