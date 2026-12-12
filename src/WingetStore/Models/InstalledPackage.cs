using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;

namespace WingetStore.Models;

/// <summary>
/// 已安装包信息。名称与 ID 来自 COM 已安装目录，版本与来源由 CLI list 补充。
/// </summary>
public partial class InstalledPackage : ObservableObject
{
    /// <summary>winget 包标识。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>显示名称。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>当前已安装版本。</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>来源名称。</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>发布者。</summary>
    public string Publisher { get; init; } = string.Empty;

    /// <summary>可用新版本，无更新时为空。</summary>
    public string? AvailableVersion { get; init; }

    /// <summary>是否存在可用更新。</summary>
    public bool HasUpgrade => !string.IsNullOrWhiteSpace(AvailableVersion);

    /// <summary>字母头像文本。</summary>
    public string Initial => PackageSummary.BuildInitial(Name);

    /// <summary>已加载的图标位图，为空时显示字母头像。</summary>
    [ObservableProperty]
    private BitmapImage? _iconSource;

    /// <summary>图标可见性。</summary>
    public Visibility IconVisibility => IconSource is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>字母头像可见性。</summary>
    public Visibility PlaceholderVisibility => IconSource is null ? Visibility.Visible : Visibility.Collapsed;

    partial void OnIconSourceChanged(BitmapImage? value)
    {
        OnPropertyChanged(nameof(IconVisibility));
        OnPropertyChanged(nameof(PlaceholderVisibility));
    }

    /// <summary>该行是否正在执行操作。</summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>卸载命令。</summary>
    public ICommand? UninstallCommand { get; set; }

    /// <summary>升级命令。</summary>
    public ICommand? UpgradeCommand { get; set; }
}
