using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WingetStore.Views;

namespace WingetStore.Services;

/// <summary>
/// Frame 导航实现，维护页面键到页面类型的映射。
/// </summary>
public sealed class NavigationService : INavigationService
{
    private static readonly Dictionary<string, Type> PageMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["home"] = typeof(HomePage),
        ["search"] = typeof(SearchPage),
        ["installed"] = typeof(InstalledPage),
        ["updates"] = typeof(UpdatesPage),
        ["detail"] = typeof(DetailPage),
        ["sources"] = typeof(SourcesPage),
        ["settings"] = typeof(SettingsPage),
    };

    private Frame? _frame;
    private string _currentPageKey = string.Empty;

    public string CurrentPageKey => _currentPageKey;

    public bool CanGoBack => _frame?.CanGoBack ?? false;

    public event EventHandler<string>? Navigated;

    public void Initialize(Frame frame)
    {
        if (_frame is not null)
        {
            _frame.Navigated -= OnFrameNavigated;
        }

        _frame = frame;
        _frame.Navigated += OnFrameNavigated;
    }

    public bool NavigateTo(string pageKey, object? parameter = null)
    {
        if (_frame is null || !PageMap.TryGetValue(pageKey, out var pageType))
        {
            return false;
        }

        if (string.Equals(_currentPageKey, pageKey, StringComparison.OrdinalIgnoreCase) && parameter is null)
        {
            return true;
        }

        var navigated = _frame.Navigate(pageType, parameter);
        if (navigated)
        {
            _currentPageKey = pageKey;
            Navigated?.Invoke(this, pageKey);
        }

        return navigated;
    }

    public bool GoBack()
    {
        if (_frame?.CanGoBack != true)
        {
            return false;
        }

        _frame.GoBack();
        return true;
    }

    private void OnFrameNavigated(object sender, NavigationEventArgs e)
    {
        var key = PageMap.FirstOrDefault(pair => pair.Value == e.SourcePageType).Key;
        if (!string.IsNullOrEmpty(key))
        {
            _currentPageKey = key;
        }
    }
}
