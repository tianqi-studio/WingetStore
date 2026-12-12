using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using WingetStore.Models;
using WingetStore.Services;

namespace WingetStore.ViewModels;

/// <summary>
/// 搜索页视图模型：300 毫秒防抖、源筛选、已安装标记与队列状态同步。
/// </summary>
public partial class SearchViewModel : ObservableObject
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

    private CancellationTokenSource? _debounceCts;
    private CancellationTokenSource? _searchCts;
    private bool _suppressDebounce;
    private bool _suppressSourceChange;
    private string _lastKeyword = string.Empty;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private WingetSource? _selectedSource;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasNoResults;

    [ObservableProperty]
    private bool _isHotKeywordsVisible = true;

    [ObservableProperty]
    private string _resultCountText = string.Empty;

    [ObservableProperty]
    private bool _isFallbackNoticeOpen;

    public SearchViewModel(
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

    /// <summary>搜索结果。</summary>
    public ObservableCollection<PackageSummary> Results { get; } = new();

    /// <summary>源下拉数据，第一项为“全部源”。</summary>
    public ObservableCollection<WingetSource> Sources { get; } = new();

    /// <summary>热门关键词。</summary>
    public ObservableCollection<string> HotKeywords { get; } = new();

    /// <summary>页面进入时初始化源列表与关键词。</summary>
    public async Task InitializeAsync(object? parameter)
    {
        await LoadSourcesAsync().ConfigureAwait(true);
        await LoadHotKeywordsAsync().ConfigureAwait(true);

        // 页面每次导航都会重建，参数可能为空（例如从导航栏进入）；
        // 此时沿用上一次的关键词，避免返回搜索页后结果凭空消失。
        var keyword = parameter as string;
        if (string.IsNullOrWhiteSpace(keyword))
        {
            keyword = _lastKeyword;
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            _suppressDebounce = true;
            SearchText = keyword;
            _suppressDebounce = false;

            // 页面重新进入时强制刷新已安装状态，保证刚完成的任务能反映出来。
            await SearchAsync(keyword, true).ConfigureAwait(true);
        }
    }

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

    [RelayCommand]
    private void OpenDetail(PackageSummary? package)
    {
        if (package is null)
        {
            return;
        }

        _navigation.NavigateTo("detail", new DetailNavigationParameter(package.Id, package.Source));
    }

    [RelayCommand]
    private async Task UseKeywordAsync(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return;
        }

        _suppressDebounce = true;
        SearchText = keyword;
        _suppressDebounce = false;
        await SearchAsync(keyword).ConfigureAwait(true);
    }

    partial void OnSearchTextChanged(string value)
    {
        if (_suppressDebounce)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            _debounceCts?.Cancel();
            Results.Clear();
            HasNoResults = false;
            ResultCountText = string.Empty;
            IsHotKeywordsVisible = true;
            return;
        }

        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        _debounceCts = new CancellationTokenSource();
        var token = _debounceCts.Token;
        _ = DebouncedSearchAsync(value, token);
    }

    partial void OnSelectedSourceChanged(WingetSource? value)
    {
        if (_suppressSourceChange || value is null)
        {
            return;
        }

        _settings.Current.LastSearchSource = value.Name;
        _ = _settings.SaveAsync();

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            _ = SearchAsync(SearchText);
        }
    }

    private async Task DebouncedSearchAsync(string keyword, CancellationToken token)
    {
        try
        {
            await Task.Delay(300, token).ConfigureAwait(true);
            await SearchAsync(keyword).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // 输入变化导致的正常取消。
        }
        catch (Exception ex)
        {
            _log.Error("防抖搜索失败", ex);
        }
    }

    private async Task SearchAsync(string keyword, bool forceInstalledRefresh = false)
    {
        _lastKeyword = keyword;

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        IsLoading = true;
        HasNoResults = false;

        try
        {
            var sourceName = SelectedSource is { IsAggregate: false } ? SelectedSource.Name : null;
            var packages = await _packages.SearchAsync(keyword, sourceName, ct).ConfigureAwait(true);
            var installed = await _packages.GetInstalledAsync(forceInstalledRefresh, ct).ConfigureAwait(true);
            var installedIds = new HashSet<string>(installed.Select(item => item.Id), StringComparer.OrdinalIgnoreCase);

            Results.Clear();
            foreach (var package in packages)
            {
                package.IsInstalled = installedIds.Contains(package.Id);
                package.IsQueued = _queue.FindActive(package.Id) is not null;
                package.InstallCommand = InstallCommand;
                package.DetailCommand = OpenDetailCommand;
                Results.Add(package);
            }

            IsHotKeywordsVisible = false;
            HasNoResults = Results.Count == 0;
            ResultCountText = Results.Count > 0
                ? $"共 {Results.Count} 个结果"
                : _packages.IsComMode
                    ? "没有匹配结果"
                    : "未获取到结果，请检查 winget 源是否可用";
            IsFallbackNoticeOpen = !_packages.IsComMode;

            // 图标异步加载，不阻塞结果呈现；加载完成后再替换占位。
            foreach (var package in Results)
            {
                _ = LoadIconAsync(package);
            }
        }
        catch (OperationCanceledException)
        {
            // 被新的搜索请求取代。
        }
        catch (Exception ex)
        {
            _log.Error($"搜索失败：{keyword}", ex);
            HasNoResults = Results.Count == 0;
            ResultCountText = "搜索失败，请稍后重试";
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>异步加载单个包图标，失败时保持字母头像。</summary>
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

    private async Task LoadSourcesAsync()
    {
        try
        {
            var sources = await _packages.GetSourcesAsync(false, CancellationToken.None).ConfigureAwait(true);
            _suppressSourceChange = true;
            Sources.Clear();
            Sources.Add(new WingetSource { Name = "全部源", Type = "聚合", IsAggregate = true });
            foreach (var source in sources)
            {
                Sources.Add(source);
            }

            SelectedSource = Sources.FirstOrDefault(item =>
                string.Equals(item.Name, _settings.Current.LastSearchSource, StringComparison.OrdinalIgnoreCase))
                ?? Sources[0];
        }
        catch (Exception ex)
        {
            _log.Warn($"加载源列表失败：{ex.Message}");
        }
        finally
        {
            _suppressSourceChange = false;
        }
    }

    private async Task LoadHotKeywordsAsync()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "curated.json");
            if (!File.Exists(path))
            {
                return;
            }

            var json = await File.ReadAllTextAsync(path).ConfigureAwait(true);
            var data = JsonSerializer.Deserialize<CuratedFile>(json, JsonOptions);
            if (data is null)
            {
                return;
            }

            HotKeywords.Clear();
            foreach (var category in data.Categories)
            {
                foreach (var id in category.Packages)
                {
                    if (HotKeywords.Count >= 8)
                    {
                        return;
                    }

                    if (!HotKeywords.Contains(id))
                    {
                        HotKeywords.Add(id);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"加载热门关键词失败：{ex.Message}");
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

    private void OnJobCompleted(object? sender, InstallJob job)
    {
        foreach (var package in Results)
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

    private sealed class CuratedFile
    {
        public List<CuratedCategory> Categories { get; set; } = new();
    }

    private sealed class CuratedCategory
    {
        public string Name { get; set; } = string.Empty;

        public List<string> Packages { get; set; } = new();
    }
}
