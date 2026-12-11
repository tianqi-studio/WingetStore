using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WingetStore.Models;

/// <summary>
/// 可升级项，数据来自 winget upgrade --include-unknown 的表格输出。
/// </summary>
public partial class UpgradeItem : ObservableObject
{
    /// <summary>winget 包标识。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>显示名称。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>当前版本。</summary>
    public string CurrentVersion { get; init; } = string.Empty;

    /// <summary>可用版本，可能为 Unknown。</summary>
    public string AvailableVersion { get; init; } = string.Empty;

    /// <summary>来源名称。</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>字母头像文本。</summary>
    public string Initial => PackageSummary.BuildInitial(Name);

    /// <summary>版本迁移文案。</summary>
    public string VersionTransition => $"{CurrentVersion} → {AvailableVersion}";

    /// <summary>该行是否正在执行升级。</summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>单项升级命令。</summary>
    public ICommand? UpgradeCommand { get; set; }
}
