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

    /// <summary>最大并发数，取值 1 到 30。</summary>
    int MaxConcurrency { get; set; }

    /// <summary>队列是否处于暂停状态。</summary>
    bool IsPaused { get; }

    /// <summary>暂停状态变化时触发。</summary>
    event EventHandler? PauseChanged;

    /// <summary>暂停调度：已运行的任务继续，排队中的任务不再启动。</summary>
    void Pause();

    /// <summary>恢复调度。</summary>
    void Resume();

    /// <summary>把排队中的任务移到队首。</summary>
    /// <returns>移动成功返回 true；任务已在运行或已结束时返回 false。</returns>
    bool MoveToFront(InstallJob job);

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
