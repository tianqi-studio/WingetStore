using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace WingetStore.Models;

/// <summary>队列任务的操作类型。</summary>
public enum InstallOperation
{
    /// <summary>安装。</summary>
    Install,

    /// <summary>升级。</summary>
    Upgrade,

    /// <summary>卸载。</summary>
    Uninstall,
}

/// <summary>队列任务状态。</summary>
public enum InstallJobStatus
{
    /// <summary>排队中。</summary>
    Queued,

    /// <summary>执行中。</summary>
    Running,

    /// <summary>成功。</summary>
    Succeeded,

    /// <summary>失败。</summary>
    Failed,

    /// <summary>已取消。</summary>
    Canceled,
}

/// <summary>
/// 安装队列中的单个任务。
/// </summary>
public partial class InstallJob : ObservableObject
{
    /// <summary>任务唯一标识。</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>目标包标识。</summary>
    public string PackageId { get; init; } = string.Empty;

    /// <summary>目标包显示名称。</summary>
    public string PackageName { get; init; } = string.Empty;

    /// <summary>操作类型。</summary>
    public InstallOperation Operation { get; init; }

    /// <summary>来源名称，卸载时为空。</summary>
    public string? Source { get; init; }

    /// <summary>指定版本，为空表示最新版。</summary>
    public string? Version { get; init; }

    /// <summary>安装范围：user、machine 或空（自动）。</summary>
    public string? Scope { get; init; }

    /// <summary>是否静默执行。</summary>
    public bool Silent { get; init; }

    /// <summary>是否强制执行。</summary>
    public bool Force { get; init; }

    /// <summary>创建时间。</summary>
    public DateTimeOffset CreatedAt { get; } = DateTimeOffset.Now;

    /// <summary>任务状态。</summary>
    [ObservableProperty]
    private InstallJobStatus _status = InstallJobStatus.Queued;

    /// <summary>进度百分比，0 到 100。</summary>
    [ObservableProperty]
    private double _progress;

    /// <summary>是否使用不确定进度条。</summary>
    [ObservableProperty]
    private bool _isIndeterminate = true;

    /// <summary>状态文案。</summary>
    [ObservableProperty]
    private string _statusText = "排队中";

    /// <summary>进度补充说明，例如下载体积。</summary>
    [ObservableProperty]
    private string _detailText = string.Empty;

    /// <summary>失败原因。</summary>
    [ObservableProperty]
    private string _errorMessage = string.Empty;

    /// <summary>排队序号，0 表示不在排队。</summary>
    [ObservableProperty]
    private int _position;

    /// <summary>该任务的取消令牌源，重试时会被替换。</summary>
    public CancellationTokenSource Cancellation { get; set; } = new();

    /// <summary>取消命令。</summary>
    public ICommand? CancelCommand { get; set; }

    /// <summary>重试命令。</summary>
    public ICommand? RetryCommand { get; set; }

    /// <summary>查看日志命令。</summary>
    public ICommand? CopyLogCommand { get; set; }

    /// <summary>置顶命令。</summary>
    public ICommand? PromoteCommand { get; set; }

    /// <summary>排队序号文本，非排队状态为空。</summary>
    public string PositionText => Position > 0 ? $"#{Position}" : string.Empty;

    /// <summary>操作类型中文名。</summary>
    public string OperationText => Operation switch
    {
        InstallOperation.Install => "安装",
        InstallOperation.Upgrade => "升级",
        InstallOperation.Uninstall => "卸载",
        _ => "操作",
    };

    /// <summary>列表标题。</summary>
    public string DisplayTitle => $"{OperationText} {PackageName}";

    /// <summary>是否可取消。</summary>
    public bool CanCancel => Status is InstallJobStatus.Queued or InstallJobStatus.Running;

    /// <summary>是否可重试。</summary>
    public bool CanRetry => Status is InstallJobStatus.Failed or InstallJobStatus.Canceled;

    /// <summary>是否可置顶：仅排队中的任务可以提前。</summary>
    public bool CanPromote => Status == InstallJobStatus.Queued;

    /// <summary>取消按钮可见性。外壳窗口的 x:Bind 不支持转换器，故直接暴露 Visibility。</summary>
    public Visibility CancelVisibility => CanCancel ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>重试按钮可见性。</summary>
    public Visibility RetryVisibility => CanRetry ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>置顶按钮可见性。</summary>
    public Visibility PromoteVisibility => CanPromote ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>是否为终态。</summary>
    public bool IsCompleted => Status is InstallJobStatus.Succeeded or InstallJobStatus.Failed or InstallJobStatus.Canceled;

    partial void OnStatusChanged(InstallJobStatus value)
    {
        StatusText = value switch
        {
            InstallJobStatus.Queued => "排队中",
            InstallJobStatus.Running => "正在执行",
            InstallJobStatus.Succeeded => "已完成",
            InstallJobStatus.Failed => "失败",
            InstallJobStatus.Canceled => "已取消",
            _ => string.Empty,
        };

        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(CanPromote));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(CancelVisibility));
        OnPropertyChanged(nameof(RetryVisibility));
        OnPropertyChanged(nameof(PromoteVisibility));
    }

    partial void OnPositionChanged(int value)
    {
        OnPropertyChanged(nameof(PositionText));
    }
}
