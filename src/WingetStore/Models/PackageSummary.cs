using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;

namespace WingetStore.Models;

/// <summary>
/// 包摘要信息，用于搜索结果、首页推荐等列表场景。
/// 版本号不从 COM 获取，因此本模型不包含版本字段。
/// </summary>
public partial class PackageSummary : ObservableObject
{
    /// <summary>winget 包标识。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>显示名称。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>发布者。</summary>
    public string Publisher { get; init; } = string.Empty;

    /// <summary>描述文本。</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>来源标识，COM 结果不提供来源，统一按 winget 处理。</summary>
    public string Source { get; init; } = "winget";

    /// <summary>是否已安装。</summary>
    [ObservableProperty]
    private bool _isInstalled;

    /// <summary>是否已存在于安装队列。</summary>
    [ObservableProperty]
    private bool _isQueued;

    /// <summary>字母头像文本。</summary>
    public string Initial => BuildInitial(Name);

    /// <summary>已加载的图标位图，为空时显示字母头像。</summary>
    [ObservableProperty]
    private BitmapImage? _iconSource;

    /// <summary>图标可见性。</summary>
    public Visibility IconVisibility => IconSource is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>字母头像可见性。</summary>
    public Visibility PlaceholderVisibility => IconSource is null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>展示用描述。COM 目录不提供描述，列表场景给出一句引导文案。</summary>
    public string DisplayDescription => string.IsNullOrWhiteSpace(Description)
        ? "点击“详情”查看应用介绍"
        : Description;

    /// <summary>安装按钮是否可用。</summary>
    public bool CanInstall => !IsInstalled && !IsQueued;

    /// <summary>安装按钮文案。</summary>
    public string InstallButtonText => IsInstalled ? "已安装" : IsQueued ? "队列中" : "安装";

    /// <summary>安装命令，由各页面视图模型注入。</summary>
    public ICommand? InstallCommand { get; set; }

    /// <summary>查看详情命令，由各页面视图模型注入。</summary>
    public ICommand? DetailCommand { get; set; }

    partial void OnIsInstalledChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(InstallButtonText));
    }

    partial void OnIsQueuedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(InstallButtonText));
    }

    partial void OnIconSourceChanged(BitmapImage? value)
    {
        OnPropertyChanged(nameof(IconVisibility));
        OnPropertyChanged(nameof(PlaceholderVisibility));
    }

    /// <summary>取名称首字符作为头像字母，空白名称回退为问号。</summary>
    internal static string BuildInitial(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "?";
        }

        var trimmed = name.Trim();
        return trimmed.Substring(0, 1).ToUpperInvariant();
    }
}
