using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using WingetStore.Models;
using WingetStore.Services;

namespace WingetStore.ViewModels;

/// <summary>首页分类分组。</summary>
public sealed class HomeCategory
{
    /// <summary>分类名称。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>分类图标字符（Segoe Fluent Icons）。</summary>
    public string Glyph { get; init; } = "\uE7B8";

    /// <summary>该分类下的包。</summary>
    public ObservableCollection<PackageSummary> Packages { get; } = new();
}

/// <summary>
/// 首页视图模型：读取 curated.json，逐类通过 COM 精确解析，失败时静默跳过。
/// </summary>
public partial class HomeViewModel : ObservableObject
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly IPackageService _packages;
    private readonly IInstallQueueService _queue;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly IIconService _icons;

    private bool _loadedOnce;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private bool _showSkeleton;

    [ObservableProperty]
    private string _searchText = string.Empty;

    public HomeViewModel(
        IPackageService packages,
        IInstallQueueService queue,
        INavigationService navigation,
        IDialogService dialogs,
        ISettingsService settings,
        ILogService log,
        IIconService icons)
    {
        _packages = packages;
        _queue = queue;
        _navigation = navigation;
        _dialogs = dialogs;
        _settings = settings;
        _log = log;
        _icons = icons;

        _queue.JobCompleted += OnJobCompleted;
    }

    /// <summary>分类集合。</summary>
    public ObservableCollection<HomeCategory> Categories { get; } = new();

    /// <summary>加载推荐内容。</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        IsEmpty = false;
        ShowSkeleton = !_loadedOnce;
        Categories.Clear();

        try
        {
            var data = await ReadCuratedAsync(CancellationToken.None).ConfigureAwait(true);
            if (data is null || data.Categories.Count == 0)
            {
                IsEmpty = true;
                return;
            }

            var installed = await _packages.GetInstalledAsync(false, CancellationToken.None).ConfigureAwait(true);
            var installedIds = new HashSet<string>(installed.Select(item => item.Id), StringComparer.OrdinalIgnoreCase);

            foreach (var category in data.Categories)
            {
                var group = new HomeCategory
                {
                    Name = category.Name,
                    Glyph = string.IsNullOrEmpty(category.Glyph) ? "\uE7B8" : category.Glyph,
                };

                foreach (var id in category.Packages)
                {
                    try
                    {
                        var package = await _packages.FindByIdAsync(id, CancellationToken.None).ConfigureAwait(true);
                        if (package is null)
                        {
                            _log.Warn($"推荐包 {id} 未在目录中找到，已跳过。");
                            continue;
                        }

                        package.IsInstalled = installedIds.Contains(package.Id);
                        package.IsQueued = _queue.FindActive(package.Id) is not null;
                        package.InstallCommand = InstallCommand;
                        package.DetailCommand = OpenDetailCommand;
                        group.Packages.Add(package);

                        _ = LoadIconAsync(package);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _log.Warn($"解析推荐包 {id} 失败：{ex.Message}");
                    }
                }

                if (group.Packages.Count > 0)
                {
                    Categories.Add(group);
                }
            }

            IsEmpty = Categories.Count == 0;
        }
        catch (Exception ex)
        {
            _log.Error("加载推荐内容失败", ex);
            IsEmpty = true;
        }
        finally
        {
            IsLoading = false;
            ShowSkeleton = false;
            _loadedOnce = true;
        }
    }

    /// <summary>跳转到搜索页。</summary>
    [RelayCommand]
    private void Search()
    {
        var keyword = SearchText.Trim();
        if (keyword.Length == 0)
        {
            return;
        }

        _navigation.NavigateTo("search", keyword);
        SearchText = string.Empty;
    }

    /// <summary>跳转到详情页。</summary>
    [RelayCommand]
    private void OpenDetail(PackageSummary? package)
    {
        if (package is null)
        {
            return;
        }

        _navigation.NavigateTo("detail", new DetailNavigationParameter(package.Id, package.Source));
    }

    /// <summary>安装推荐包。</summary>
    [RelayCommand]
    private async Task InstallAsync(PackageSummary? package)
    {
        if (package is null)
        {
            return;
        }

        if (package.IsInstalled)
        {
            await _dialogs
                .ShowMessageAsync("已安装", $"{package.Name} 已在本机安装，可在“已安装”页面管理或卸载。")
                .ConfigureAwait(true);
            return;
        }

        if (package.IsQueued)
        {
            await _dialogs
                .ShowMessageAsync("已在队列中", "该应用已有未完成的任务，请在右侧任务队列中查看进度。")
                .ConfigureAwait(true);
            return;
        }

        if (_settings.Current.ConfirmBeforeInstall)
        {
            var confirmed = await _dialogs
                .ConfirmAsync("安装确认", $"确定要安装 {package.Name} 吗？", "安装", "取消")
                .ConfigureAwait(true);
            if (!confirmed)
            {
                return;
            }
        }

        var job = new InstallJob
        {
            PackageId = package.Id,
            PackageName = package.Name,
            Operation = InstallOperation.Install,
            Source = package.Source,
            Silent = _settings.Current.SilentInstall,
            Scope = MapScope(_settings.Current.DefaultScope),
        };

        if (_queue.Enqueue(job) is not null)
        {
            package.IsQueued = true;
        }
    }

    private static string? MapScope(string scope)
    {
        return scope switch
        {
            "User" => "user",
            "Machine" => "machine",
            _ => null,
        };
    }

    private async Task<CuratedFile?> ReadCuratedAsync(CancellationToken ct)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "curated.json");
        if (!File.Exists(path))
        {
            _log.Warn($"未找到推荐数据文件：{path}");
            return null;
        }

        var json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(true);
        return JsonSerializer.Deserialize<CuratedFile>(json, JsonOptions);
    }

    /// <summary>异步加载推荐卡片图标，失败时保持字母头像。</summary>
    private async Task LoadIconAsync(PackageSummary package)
    {
        try
        {
            var path = await _icons
                .GetIconAsync(package.Id, package.Name, package.IsInstalled, CancellationToken.None)
                .ConfigureAwait(true);

            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            package.IconSource = new BitmapImage
            {
                UriSource = new Uri(path),
                DecodePixelWidth = 64,
            };
        }
        catch (Exception ex)
        {
            _log.Warn($"加载图标失败：{package.Id}，{ex.Message}");
        }
    }

    private void OnJobCompleted(object? sender, InstallJob job)
    {
        foreach (var category in Categories)
        {
            foreach (var package in category.Packages)
            {
                if (!string.Equals(package.Id, job.PackageId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                package.IsQueued = false;
                if (job.Status == InstallJobStatus.Succeeded)
                {
                    package.IsInstalled = job.Operation != InstallOperation.Uninstall;
                }
            }
        }
    }

    private sealed class CuratedFile
    {
        public List<CuratedCategory> Categories { get; set; } = new();
    }

    private sealed class CuratedCategory
    {
        public string Name { get; set; } = string.Empty;

        public string Glyph { get; set; } = string.Empty;

        public List<string> Packages { get; set; } = new();
    }
}
