using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetStore.Models;
using WingetStore.Services;

namespace WingetStore.ViewModels;

/// <summary>
/// 更新页视图模型：展示可升级项，支持单项与全部升级。
/// </summary>
public partial class UpdatesViewModel : ObservableObject
{
    private readonly IPackageService _packages;
    private readonly IInstallQueueService _queue;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private bool _isBusyAll;

    [ObservableProperty]
    private string _countText = "正在检查更新…";

    public UpdatesViewModel(
        IPackageService packages,
        IInstallQueueService queue,
        ISettingsService settings,
        ILogService log)
    {
        _packages = packages;
        _queue = queue;
        _settings = settings;
        _log = log;

        _queue.JobCompleted += OnJobCompleted;
    }

    /// <summary>可升级项。</summary>
    public ObservableCollection<UpgradeItem> Items { get; } = new();

    /// <summary>加载可升级列表。</summary>
    public async Task LoadAsync(bool forceRefresh)
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        CountText = "正在检查更新…";

        try
        {
            var items = await _packages.GetUpgradesAsync(forceRefresh, CancellationToken.None).ConfigureAwait(true);
            Items.Clear();
            foreach (var item in items)
            {
                item.UpgradeCommand = UpgradeOneCommand;
                Items.Add(item);
            }

            IsEmpty = Items.Count == 0;
            CountText = Items.Count == 0 ? "所有应用均为最新版本" : $"{Items.Count} 个应用可升级";
        }
        catch (Exception ex)
        {
            _log.Error("加载可升级列表失败", ex);
            CountText = "检查更新失败";
            IsEmpty = Items.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadAsync(true).ConfigureAwait(true);
    }

    [RelayCommand]
    private void UpgradeOne(UpgradeItem? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsBusy = true;
        if (_queue.Enqueue(BuildJob(item)) is null)
        {
            item.IsBusy = false;
        }
    }

    [RelayCommand]
    private void UpgradeAll()
    {
        if (IsBusyAll || Items.Count == 0)
        {
            return;
        }

        IsBusyAll = true;
        try
        {
            foreach (var item in Items.ToList())
            {
                if (_queue.FindActive(item.Id) is not null)
                {
                    item.IsBusy = true;
                    continue;
                }

                item.IsBusy = true;
                if (_queue.Enqueue(BuildJob(item)) is null)
                {
                    item.IsBusy = false;
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error("批量升级入队失败", ex);
        }
        finally
        {
            IsBusyAll = false;
        }
    }

    private InstallJob BuildJob(UpgradeItem item)
    {
        var version = item.AvailableVersion;
        if (string.Equals(version, "Unknown", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(version, "未知", StringComparison.Ordinal))
        {
            version = null;
        }

        return new InstallJob
        {
            PackageId = item.Id,
            PackageName = item.Name,
            Operation = InstallOperation.Upgrade,
            Source = item.Source,
            Version = version,
            Silent = _settings.Current.SilentInstall,
        };
    }

    private void OnJobCompleted(object? sender, InstallJob job)
    {
        _ = HandleJobCompletedAsync(job);
    }

    private async Task HandleJobCompletedAsync(InstallJob job)
    {
        try
        {
            foreach (var item in Items)
            {
                if (string.Equals(item.Id, job.PackageId, StringComparison.OrdinalIgnoreCase))
                {
                    item.IsBusy = false;
                }
            }

            await Task.Delay(1200).ConfigureAwait(true);
            await LoadAsync(true).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Warn($"刷新可升级列表失败：{ex.Message}");
        }
    }
}
