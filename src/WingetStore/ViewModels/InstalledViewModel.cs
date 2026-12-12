using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using WingetStore.Models;
using WingetStore.Services;
using Windows.Storage.Pickers;

namespace WingetStore.ViewModels;

/// <summary>
/// 已安装页视图模型：本地筛选排序、导出清单、卸载与升级入队。
/// </summary>
public partial class InstalledViewModel : ObservableObject
{
    private readonly IPackageService _packages;
    private readonly IInstallQueueService _queue;
    private readonly IWingetCliService _cli;
    private readonly IDialogService _dialogs;
    private readonly INotificationService _notification;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly IIconService _icons;

    private List<InstalledPackage> _all = new();

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private int _sortIndex;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private bool _isExporting;

    public InstalledViewModel(
        IPackageService packages,
        IInstallQueueService queue,
        IWingetCliService cli,
        IDialogService dialogs,
        INotificationService notification,
        ISettingsService settings,
        ILogService log,
        IIconService icons)
    {
        _packages = packages;
        _queue = queue;
        _cli = cli;
        _dialogs = dialogs;
        _notification = notification;
        _settings = settings;
        _log = log;
        _icons = icons;

        _queue.JobCompleted += OnJobCompleted;
    }

    /// <summary>当前展示的已安装项。</summary>
    public ObservableCollection<InstalledPackage> Items { get; } = new();

    /// <summary>排序选项。</summary>
    public ObservableCollection<string> SortOptions { get; } = new() { "按名称", "按发布者" };

    /// <summary>加载已安装列表。</summary>
    public async Task LoadAsync(bool forceRefresh)
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var items = await _packages.GetInstalledAsync(forceRefresh, CancellationToken.None).ConfigureAwait(true);
            _all = items.ToList();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            _log.Error("加载已安装列表失败", ex);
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
    private async Task UninstallAsync(InstalledPackage? package)
    {
        if (package is null)
        {
            return;
        }

        var confirmed = await _dialogs
            .ConfirmAsync("卸载确认", $"确定要卸载 {package.Name} 吗？该操作不可撤销。", "卸载", "取消")
            .ConfigureAwait(true);
        if (!confirmed)
        {
            return;
        }

        package.IsBusy = true;

        var job = new InstallJob
        {
            PackageId = package.Id,
            PackageName = package.Name,
            Operation = InstallOperation.Uninstall,
            Silent = true,
        };

        if (_queue.Enqueue(job) is null)
        {
            package.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UpgradeAsync(InstalledPackage? package)
    {
        if (package is null || !package.HasUpgrade)
        {
            return;
        }

        package.IsBusy = true;

        var version = package.AvailableVersion;
        if (string.Equals(version, "Unknown", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(version, "未知", StringComparison.Ordinal))
        {
            version = null;
        }

        var job = new InstallJob
        {
            PackageId = package.Id,
            PackageName = package.Name,
            Operation = InstallOperation.Upgrade,
            Source = package.Source,
            Version = version,
            Silent = _settings.Current.SilentInstall,
        };

        if (_queue.Enqueue(job) is null)
        {
            package.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (App.MainWindow is null)
        {
            return;
        }

        IsExporting = true;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedFileName = $"winget-export-{DateTime.Now:yyyyMMdd-HHmmss}",
            };
            picker.FileTypeChoices.Add("JSON 文件", new List<string> { ".json" });

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            var result = await _cli.ExportAsync(file.Path, CancellationToken.None).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                _notification.ShowInfo("导出完成", file.Path);
                await _dialogs.ShowMessageAsync("导出完成", $"清单已保存到：{file.Path}").ConfigureAwait(true);
            }
            else
            {
                await _dialogs
                    .ShowErrorAsync("导出失败", "winget 返回了错误，请查看详细输出。", result.CombinedOutput)
                    .ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _log.Error("导出清单失败", ex);
            await _dialogs.ShowErrorAsync("导出失败", "无法完成导出。", ex.Message).ConfigureAwait(true);
        }
        finally
        {
            IsExporting = false;
        }
    }

    partial void OnFilterTextChanged(string value)
    {
        ApplyFilter();
    }

    partial void OnSortIndexChanged(int value)
    {
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        IEnumerable<InstalledPackage> query = _all;

        var keyword = FilterText.Trim();
        if (keyword.Length > 0)
        {
            query = query.Where(item =>
                item.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                item.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                item.Publisher.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        query = SortIndex == 1
            ? query.OrderBy(item => item.Publisher, StringComparer.OrdinalIgnoreCase)
            : query.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase);

        Items.Clear();
        foreach (var item in query)
        {
            item.UninstallCommand = UninstallCommand;
            item.UpgradeCommand = UpgradeCommand;
            Items.Add(item);
            _ = LoadIconAsync(item);
        }

        IsEmpty = Items.Count == 0;
    }

    /// <summary>异步加载已安装包图标，本地提取失败时保持字母头像。</summary>
    private async Task LoadIconAsync(InstalledPackage item)
    {
        try
        {
            var path = await _icons
                .GetIconAsync(item.Id, item.Name, true, CancellationToken.None)
                .ConfigureAwait(true);

            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            item.IconSource = new BitmapImage
            {
                UriSource = new Uri(path),
                DecodePixelWidth = 64,
            };
        }
        catch (Exception ex)
        {
            _log.Warn($"加载图标失败：{item.Id}，{ex.Message}");
        }
    }

    private void OnJobCompleted(object? sender, InstallJob job)
    {
        _ = HandleJobCompletedAsync(job);
    }

    private async Task HandleJobCompletedAsync(InstallJob job)
    {
        try
        {
            foreach (var item in _all)
            {
                if (string.Equals(item.Id, job.PackageId, StringComparison.OrdinalIgnoreCase))
                {
                    item.IsBusy = false;
                }
            }

            // winget 写入注册表存在延迟，等待 1 秒后再刷新。
            await Task.Delay(1200).ConfigureAwait(true);
            await LoadAsync(true).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Warn($"刷新已安装列表失败：{ex.Message}");
        }
    }
}
