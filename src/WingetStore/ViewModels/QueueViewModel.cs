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

    public QueueViewModel(IInstallQueueService queue, IDialogService dialogs)
    {
        _queue = queue;
        _dialogs = dialogs;

        _queue.Jobs.CollectionChanged += OnJobsCollectionChanged;

        foreach (var job in _queue.Jobs)
        {
            Attach(job);
        }

        UpdateEmpty();
    }

    /// <summary>任务集合。</summary>
    public ObservableCollection<InstallJob> Jobs => _queue.Jobs;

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
    }

    private void UpdateEmpty()
    {
        IsEmpty = Jobs.Count == 0;
    }
}
