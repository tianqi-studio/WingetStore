using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetStore.Models;
using WingetStore.Services;

namespace WingetStore.ViewModels;

/// <summary>
/// 队列抽屉视图模型：直接暴露服务的任务集合，并注入行内命令。
/// </summary>
public partial class QueueViewModel : ObservableObject
{
    private readonly IInstallQueueService _queue;
    private readonly IDialogService _dialogs;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _isPaused;

    public QueueViewModel(IInstallQueueService queue, IDialogService dialogs)
    {
        _queue = queue;
        _dialogs = dialogs;

        _queue.Jobs.CollectionChanged += OnJobsCollectionChanged;
        _queue.PauseChanged += OnPauseChanged;
        _isPaused = _queue.IsPaused;

        foreach (var job in _queue.Jobs)
        {
            Attach(job);
        }

        UpdateEmpty();
    }

    /// <summary>任务集合。</summary>
    public ObservableCollection<InstallJob> Jobs => _queue.Jobs;

    /// <summary>暂停按钮文案。</summary>
    public string PauseButtonText => IsPaused ? "继续" : "暂停";

    /// <summary>暂停状态提示，为空表示正常调度。</summary>
    public string PauseHint => IsPaused ? "已暂停：排队中的任务不会启动" : string.Empty;

    [RelayCommand]
    private void Cancel(InstallJob? job)
    {
        if (job is not null)
        {
            _queue.Cancel(job);
        }
    }

    [RelayCommand]
    private void Retry(InstallJob? job)
    {
        if (job is not null)
        {
            _queue.Retry(job);
        }
    }

    [RelayCommand]
    private void ClearCompleted()
    {
        _queue.ClearCompleted();
    }

    [RelayCommand]
    private void TogglePause()
    {
        if (_queue.IsPaused)
        {
            _queue.Resume();
        }
        else
        {
            _queue.Pause();
        }
    }

    [RelayCommand]
    private void Promote(InstallJob? job)
    {
        if (job is not null)
        {
            _queue.MoveToFront(job);
        }
    }

    [RelayCommand]
    private async Task ShowLogAsync(InstallJob? job)
    {
        if (job is null)
        {
            return;
        }

        var detail = string.IsNullOrWhiteSpace(job.ErrorMessage)
            ? $"任务：{job.DisplayTitle}{Environment.NewLine}状态：{job.StatusText}{Environment.NewLine}进度：{job.Progress:0}%"
            : job.ErrorMessage;

        await _dialogs.ShowErrorAsync("任务详情", job.DisplayTitle, detail).ConfigureAwait(true);
    }

    private void OnJobsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (var item in e.NewItems)
            {
                if (item is InstallJob job)
                {
                    Attach(job);
                }
            }
        }

        UpdateEmpty();
    }

    private void Attach(InstallJob job)
    {
        job.CancelCommand = CancelCommand;
        job.RetryCommand = RetryCommand;
        job.CopyLogCommand = ShowLogCommand;
        job.PromoteCommand = PromoteCommand;
    }

    private void OnPauseChanged(object? sender, EventArgs e)
    {
        IsPaused = _queue.IsPaused;
        OnPropertyChanged(nameof(PauseButtonText));
        OnPropertyChanged(nameof(PauseHint));
    }

    private void UpdateEmpty()
    {
        IsEmpty = Jobs.Count == 0;
    }
}
