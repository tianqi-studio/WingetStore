using System.Collections.ObjectModel;
using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// 单消费者安装队列，支持并发上限、取消当前任务、失败重试与清理已完成任务。
/// </summary>
public interface IInstallQueueService
{
    /// <summary>全部任务（含已完成），必须在 UI 线程读取。</summary>
    ObservableCollection<InstallJob> Jobs { get; }

    /// <summary>最大并发数，取值 1 到 3。</summary>
    int MaxConcurrency { get; set; }

    /// <summary>启动队列处理循环，由应用初始化阶段调用一次。</summary>
    void Start();

    /// <summary>入队一个任务；同一包已有未完成任务时返回 null。</summary>
    InstallJob? Enqueue(InstallJob job);

    /// <summary>取消指定任务（排队中或执行中）。</summary>
    void Cancel(InstallJob job);

    /// <summary>重试失败或已取消的任务。</summary>
    void Retry(InstallJob job);

    /// <summary>移除已进入终态的任务。</summary>
    void ClearCompleted();

    /// <summary>查找指定包当前未完成的任务。</summary>
    InstallJob? FindActive(string packageId);

    /// <summary>任务成功入队时触发，用于即时反馈。</summary>
    event EventHandler<InstallJob>? JobEnqueued;

    /// <summary>任务进入终态时触发，参数为该任务。</summary>
    event EventHandler<InstallJob>? JobCompleted;

    /// <summary>任务集合或任务状态发生变化时触发，用于刷新徽标。</summary>
    event EventHandler? JobsChanged;
}
