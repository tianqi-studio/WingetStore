using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using WingetStore.Models;
using WingetStore.Services;

namespace WingetStore.ViewModels;

/// <summary>
/// 外壳视图模型：标题栏搜索、主题切换、队列抽屉与全局提示。
/// </summary>
public partial class ShellViewModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly IInstallQueueService _queue;
    private readonly ISettingsService _settings;
    private readonly IPackageService _packages;
    private readonly ILogService _log;

    [ObservableProperty]
    private int _upgradeCount;

    [ObservableProperty]
    private int _queueCount;

    [ObservableProperty]
    private bool _isQueueOpen;

    [ObservableProperty]
    private string _globalSearchText = string.Empty;

    [ObservableProperty]
    private string _themeGlyph = "\uE793";

    [ObservableProperty]
    private bool _isFallbackNoticeOpen;

    [ObservableProperty]
    private string _fallbackNoticeMessage = string.Empty;

    public ShellViewModel(
        INavigationService navigation,
        IInstallQueueService queue,
        ISettingsService settings,
        IPackageService packages,
        ILogService log,
        QueueViewModel queueViewModel)
    {
        _navigation = navigation;
        _queue = queue;
        _settings = settings;
        _packages = packages;
        _log = log;

        Queue = queueViewModel;

        _queue.JobsChanged += OnJobsChanged;
        _packages.ComFallbackOccurred += OnComFallbackOccurred;
    }

    /// <summary>队列抽屉视图模型。</summary>
    public QueueViewModel Queue { get; }

    /// <summary>是否存在可升级项。</summary>
    public bool HasUpgrades => UpgradeCount > 0;

    /// <summary>队列中是否存在未完成任务。</summary>
    public bool HasQueueItems => QueueCount > 0;

    /// <summary>可升级徽标可见性。Window 中的 x:Bind 不能使用转换器，故直接暴露 Visibility。</summary>
    public Visibility UpgradeBadgeVisibility => HasUpgrades ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>队列徽标可见性。</summary>
    public Visibility QueueBadgeVisibility => HasQueueItems ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>应用初始化后同步主题图标并刷新升级计数。</summary>
    public async Task InitializeAsync()
    {
        UpdateThemeGlyph(_settings.Current.Theme);
        await RefreshUpgradeCountAsync();
    }

    /// <summary>重新统计可升级数量。</summary>
    public async Task RefreshUpgradeCountAsync()
    {
        try
        {
            var items = await _packages.GetUpgradesAsync(false, CancellationToken.None);
            UpgradeCount = items.Count;
        }
        catch (Exception ex)
        {
            _log.Warn($"刷新升级数量失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private void Navigate(string? pageKey)
    {
        if (string.IsNullOrWhiteSpace(pageKey))
        {
            return;
        }

        _navigation.NavigateTo(pageKey);

        if (pageKey is "home" or "updates" or "installed")
        {
            _ = RefreshUpgradeCountAsync();
        }
    }

    [RelayCommand]
    private async Task ToggleThemeAsync()
    {
        var next = _settings.Current.Theme switch
        {
            "System" => "Light",
            "Light" => "Dark",
            _ => "System",
        };

        _settings.Current.Theme = next;
        await _settings.SaveAsync();
        App.ApplyTheme(next);
        UpdateThemeGlyph(next);
    }

    [RelayCommand]
    private void ToggleQueue()
    {
        IsQueueOpen = !IsQueueOpen;
    }

    [RelayCommand]
    private void SubmitGlobalSearch()
    {
        var keyword = GlobalSearchText.Trim();
        if (keyword.Length == 0)
        {
            return;
        }

        _navigation.NavigateTo("search", keyword);
        GlobalSearchText = string.Empty;
    }

    [RelayCommand]
    private void DismissFallback()
    {
        IsFallbackNoticeOpen = false;
    }

    partial void OnUpgradeCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasUpgrades));
        OnPropertyChanged(nameof(UpgradeBadgeVisibility));
    }

    partial void OnQueueCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasQueueItems));
        OnPropertyChanged(nameof(QueueBadgeVisibility));
    }

    private void OnJobsChanged(object? sender, EventArgs e)
    {
        QueueCount = _queue.Jobs.Count(job => !job.IsCompleted);
    }

    private void OnComFallbackOccurred(object? sender, string message)
    {
        FallbackNoticeMessage = message;
        IsFallbackNoticeOpen = true;
    }

    private void UpdateThemeGlyph(string theme)
    {
        ThemeGlyph = theme switch
        {
            "Light" => "\uE706",
            "Dark" => "\uE708",
            _ => "\uE793",
        };
    }
}
