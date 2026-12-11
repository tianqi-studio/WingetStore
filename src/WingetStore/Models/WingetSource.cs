using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WingetStore.Models;

/// <summary>
/// winget 源信息，数据来自 source list 的表格输出。
/// </summary>
public partial class WingetSource : ObservableObject
{
    /// <summary>源名称。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>源地址，对应 source list 的 Argument 列。</summary>
    public string Url { get; init; } = string.Empty;

    /// <summary>源类型：显式添加或系统默认。</summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>是否为虚拟的“全部源”项，仅用于搜索页下拉。</summary>
    public bool IsAggregate { get; init; }

    /// <summary>该行是否正在执行操作。</summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>刷新命令。</summary>
    public ICommand? RefreshCommand { get; set; }

    /// <summary>删除命令。</summary>
    public ICommand? RemoveCommand { get; set; }
}
