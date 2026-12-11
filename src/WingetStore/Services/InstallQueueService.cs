using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// 安装队列实现：单泵调度，按最大并发启动任务，任务状态变更统一回到 UI 线程。
/// </summary>
public sealed class InstallQueueService : IInstallQueueService
{
    private readonly Queue<InstallJob> _pending = new();
    private readonly object _pendingSync = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly IWingetCliService _cli;
    private readonly IPackageService _packages;
    private readonly INotificationService _notification;
    private readonly ILogService _log;
    private readonly DispatcherQueue _dispatcher;

    private int _running;
    private int _maxConcurrency = 1;
    private bool _started;
    private volatile bool _isPaused;

    public InstallQueueService(
        IWingetCliService cli,
        IPackageService packages,
        INotificationService notification,
        ILogService log)
    {
        _cli = cli;
        _packages = packages;
        _notification = notification;
        _log = log;
        _dispatcher = DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("安装队列必须在 UI 线程创建。");
    }

    public ObservableCollection<InstallJob> Jobs { get; } = new();

    public int MaxConcurrency
    {
        get => Volatile.Read(ref _maxConcurrency);
        set
        {
            Volatile.Write(ref _maxConcurrency, Math.Clamp(value, 1, 30));
            if (_started)
            {
                _wake.Release();
            }
        }
    }

    public bool IsPaused => _isPaused;

    public event EventHandler? PauseChanged;

    public void Pause()
    {
        if (_isPaused)
        {
            return;
        }

        _isPaused = true;
        _log.Info("队列已暂停，排队中的任务不再启动。");
        RunOnUi(() => PauseChanged?.Invoke(this, EventArgs.Empty));
    }

    public void Resume()
    {
        if (!_isPaused)
        {
            return;
        }

        _isPaused = false;
        _log.Info("队列已恢复。");
        RunOnUi(() => PauseChanged?.Invoke(this, EventArgs.Empty));

        if (_started)
        {
            _wake.Release();
        }
    }

    public bool MoveToFront(InstallJob job)
    {
        if (job.Status != InstallJobStatus.Queued)
        {
            return false;
        }

        lock (_pendingSync)
        {
            if (!_pending.Contains(job))
            {
                return false;
            }

            var rest = _pending.Where(item => !ReferenceEquals(item, job)).ToList();
            _pending.Clear();
            _pending.Enqueue(job);
            foreach (var item in rest)
            {
                _pending.Enqueue(item);
            }
        }

        RunOnUi(UpdatePositions);
        _log.Info($"任务 {job.PackageId} 已移到队首。");

        if (_started)
        {
            _wake.Release();
        }

        return true;
    }

    public event EventHandler<InstallJob>? JobEnqueued;

    public event EventHandler<InstallJob>? JobCompleted;

    public event EventHandler? JobsChanged;

    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _ = Task.Run(PumpAsync);
        _log.Info($"安装队列已启动，最大并发 {MaxConcurrency}。");
    }

    public InstallJob? Enqueue(InstallJob job)
    {
        if (FindActive(job.PackageId) is not null)
        {
            _log.Warn($"包 {job.PackageId} 已在队列中，忽略重复入队。");
            return null;
        }

        RunOnUi(() =>
        {
            Jobs.Add(job);
            UpdatePositions();
            JobsChanged?.Invoke(this, EventArgs.Empty);
            JobEnqueued?.Invoke(this, job);
        });

        lock (_pendingSync)
        {
            _pending.Enqueue(job);
        }

        if (_started)
        {
            _wake.Release();
        }

        return job;
    }

    public void Cancel(InstallJob job)
    {
        if (job.IsCompleted)
        {
            return;
        }

        try
        {
            job.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 令牌源已释放，忽略。
        }

        if (job.Status == InstallJobStatus.Queued)
        {
            Complete(job, InstallJobStatus.Canceled, null);
        }
    }

    public void Retry(InstallJob job)
    {
        if (!job.CanRetry)
        {
            return;
        }

        job.Cancellation = new CancellationTokenSource();

        RunOnUi(() =>
        {
            job.Progress = 0;
            job.IsIndeterminate = true;
            job.ErrorMessage = string.Empty;
            job.DetailText = string.Empty;
            job.Status = InstallJobStatus.Queued;
            UpdatePositions();
            JobsChanged?.Invoke(this, EventArgs.Empty);
        });

        lock (_pendingSync)
        {
            _pending.Enqueue(job);
        }

        if (_started)
        {
            _wake.Release();
        }
    }

    public void ClearCompleted()
    {
        RunOnUi(() =>
        {
            for (var i = Jobs.Count - 1; i >= 0; i--)
            {
                if (Jobs[i].IsCompleted)
                {
                    Jobs.RemoveAt(i);
                }
            }

            JobsChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public InstallJob? FindActive(string packageId)
    {
        return Jobs.FirstOrDefault(job =>
            !job.IsCompleted &&
            string.Equals(job.PackageId, packageId, StringComparison.OrdinalIgnoreCase));
    }

    private async Task PumpAsync()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            try
            {
                await _wake.WaitAsync(_shutdown.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            // 暂停期间不消费队列，已运行的任务仍会自然结束。
            if (_isPaused)
            {
                continue;
            }

            while (!_shutdown.IsCancellationRequested && !_isPaused)
            {
                if (Volatile.Read(ref _running) >= MaxConcurrency)
                {
                    break;
                }

                if (!TryTakePending(out var job))
                {
                    break;
                }

                if (job.Status == InstallJobStatus.Canceled)
                {
                    continue;
                }

                Interlocked.Increment(ref _running);
                _ = RunJobAsync(job);
            }
        }
    }

    private bool TryTakePending(out InstallJob job)
    {
        lock (_pendingSync)
        {
            if (_pending.Count > 0)
            {
                job = _pending.Dequeue();
                return true;
            }
        }

        job = null!;
        return false;
    }

    /// <summary>按队列顺序重排界面上的排队序号，必须在 UI 线程调用。</summary>
    private void UpdatePositions()
    {
        var position = 0;
        foreach (var item in Jobs)
        {
            if (item.Status == InstallJobStatus.Queued)
            {
                position++;
                item.Position = position;
            }
            else
            {
                item.Position = 0;
            }
        }
    }

    private async Task RunJobAsync(InstallJob job)
    {
        try
        {
            RunOnUi(() =>
            {
                job.Status = InstallJobStatus.Running;
                job.Progress = 0;
                job.IsIndeterminate = true;
                job.DetailText = "准备中…";
                JobsChanged?.Invoke(this, EventArgs.Empty);
            });

            // 操作前强制刷新已安装缓存，避免并发期间读到过期状态。
            try
            {
                await _packages.GetInstalledAsync(true, job.Cancellation.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.Warn($"安装前刷新已安装缓存失败：{ex.Message}");
            }

            var progress = new DelegateProgress(value => RunOnUi(() => ApplyProgress(job, value)));

            var result = job.Operation switch
            {
                InstallOperation.Install => await _cli.InstallAsync(
                    job.PackageId,
                    job.Source,
                    job.Version,
                    job.Scope,
                    job.Silent,
                    job.Force,
                    progress,
                    job.Cancellation.Token).ConfigureAwait(false),

                InstallOperation.Upgrade => await _cli.UpgradeAsync(
                    job.PackageId,
                    job.Version,
                    job.Silent,
                    job.Force,
                    progress,
                    job.Cancellation.Token).ConfigureAwait(false),

                InstallOperation.Uninstall => await _cli.UninstallAsync(
                    job.PackageId,
                    progress,
                    job.Cancellation.Token).ConfigureAwait(false),

                _ => throw new InvalidOperationException("未知的任务类型。"),
            };

            if (result.IsCanceled)
            {
                Complete(job, InstallJobStatus.Canceled, null);
            }
            else if (result.IsSuccess)
            {
                Complete(job, InstallJobStatus.Succeeded, null);
            }
            else
            {
                var error = string.IsNullOrWhiteSpace(result.StdErr) ? result.CombinedOutput : result.StdErr;
                _log.Error($"任务失败：{job.PackageId}（退出码 {result.ExitCode}）{Environment.NewLine}{error}");
                Complete(job, InstallJobStatus.Failed, Trim(error));
            }
        }
        catch (OperationCanceledException)
        {
            Complete(job, InstallJobStatus.Canceled, null);
        }
        catch (Exception ex)
        {
            _log.Error($"任务执行异常：{job.PackageId}", ex);
            Complete(job, InstallJobStatus.Failed, Trim(ex.Message));
        }
        finally
        {
            Interlocked.Decrement(ref _running);
            if (!_shutdown.IsCancellationRequested)
            {
                _wake.Release();
            }

            _ = RefreshAfterDelayAsync();
        }
    }

    private async Task RefreshAfterDelayAsync()
    {
        try
        {
            await Task.Delay(1000, CancellationToken.None).ConfigureAwait(false);

            // 先失效缓存再刷新，避免页面重建时读到任务开始前的旧列表。
            _packages.InvalidateCache();
            await _packages.GetInstalledAsync(true, CancellationToken.None).ConfigureAwait(false);
            await _packages.GetUpgradesAsync(true, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"完成后刷新缓存失败：{ex.Message}");
        }
    }

    private void Complete(InstallJob job, InstallJobStatus status, string? error)
    {
        RunOnUi(() =>
        {
            job.Status = status;
            job.IsIndeterminate = false;

            if (status == InstallJobStatus.Succeeded)
            {
                job.Progress = 100;
                job.DetailText = "执行完成";
            }
            else if (status == InstallJobStatus.Canceled)
            {
                job.DetailText = "已取消";
            }
            else if (status == InstallJobStatus.Failed)
            {
                job.DetailText = "执行失败";
            }

            job.ErrorMessage = error ?? string.Empty;
            UpdatePositions();
            JobsChanged?.Invoke(this, EventArgs.Empty);
            JobCompleted?.Invoke(this, job);

            if (status == InstallJobStatus.Succeeded)
            {
                _notification.ShowInstalled(job.PackageName);
            }
            else if (status == InstallJobStatus.Failed)
            {
                _notification.ShowFailed(job.PackageName, error ?? "未知错误");
            }
        });
    }

    private static void ApplyProgress(InstallJob job, WingetProgress value)
    {
        if (value.Percent is double percent)
        {
            job.Progress = percent;
            job.IsIndeterminate = false;
        }
        else
        {
            job.IsIndeterminate = true;
        }

        if (!string.IsNullOrWhiteSpace(value.ByteText))
        {
            job.DetailText = value.ByteText;
        }
        else if (!string.IsNullOrWhiteSpace(value.StatusText))
        {
            job.DetailText = value.StatusText;
        }
    }

    private static string Trim(string text)
    {
        const int limit = 2000;
        return text.Length <= limit ? text : text.Substring(0, limit) + "…";
    }

    private void RunOnUi(Action action)
    {
        if (_dispatcher.HasThreadAccess)
        {
            action();
            return;
        }

        _dispatcher.TryEnqueue(() => action());
    }

    /// <summary>把 IProgress 回调直接映射到指定委托，避免 Progress&lt;T&gt; 捕获错误上下文。</summary>
    private sealed class DelegateProgress : IProgress<WingetProgress>
    {
        private readonly Action<WingetProgress> _handler;

        public DelegateProgress(Action<WingetProgress> handler)
        {
            _handler = handler;
        }

        public void Report(WingetProgress value) => _handler(value);
    }
}
