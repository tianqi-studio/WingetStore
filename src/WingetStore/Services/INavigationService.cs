using Microsoft.UI.Xaml.Controls;

namespace WingetStore.Services;

/// <summary>
/// 页面导航服务，维护唯一的 Frame 与页面键映射。
/// </summary>
public interface INavigationService
{
    /// <summary>绑定导航用的 Frame，由外壳窗口调用一次。</summary>
    void Initialize(Frame frame);

    /// <summary>导航到指定页面键，可选携带参数；未知页面键返回 false。</summary>
    bool NavigateTo(string pageKey, object? parameter = null);

    /// <summary>返回上一页。</summary>
    bool GoBack();

    /// <summary>当前是否可返回。</summary>
    bool CanGoBack { get; }

    /// <summary>当前页面键。</summary>
    string CurrentPageKey { get; }

    /// <summary>导航成功后触发，参数为页面键。</summary>
    event EventHandler<string>? Navigated;
}
