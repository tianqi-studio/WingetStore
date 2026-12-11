using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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

    [ObservableProperty]
    private bool _isNotificationOpen;

    [ObservableProperty]
    private string _notificationTitle = string.Empty;

    [ObservableProperty]
    private string _notificationMessage = string.Empty;

    [ObservableProperty]
    private InfoBarSeverity _notificationSeverity = InfoBarSeverity.Informational;

    private int _notificationToken;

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
        _queue.JobEnqueued += OnJobEnqueued;
        _queue.JobCompleted += OnJobCompleted;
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

    private void OnJobEnqueued(object? sender, InstallJob job)
    {
        ShowNotification("已加入队列", $"{job.DisplayTitle} · {job.StatusText}", InfoBarSeverity.Informational);

        // 立即展开队列，避免用户以为点击没有反应。
        IsQueueOpen = true;
    }

    private void OnJobCompleted(object? sender, InstallJob job)
    {
        switch (job.Status)
        {
            case InstallJobStatus.Succeeded:
                ShowNotification("执行完成", job.DisplayTitle, InfoBarSeverity.Success);
                break;

            case InstallJobStatus.Failed:
                ShowNotification("执行失败", $"{job.DisplayTitle}：{FirstLine(job.ErrorMessage)}", InfoBarSeverity.Error);
                break;

            default:
                ShowNotification("任务已取消", job.DisplayTitle, InfoBarSeverity.Warning);
                break;
        }
    }

    private void ShowNotification(string title, string message, InfoBarSeverity severity)
    {
        _notificationToken++;
        var token = _notificationToken;

        NotificationTitle = title;
        NotificationMessage = message;
        NotificationSeverity = severity;
        IsNotificationOpen = true;

        _ = CloseNotificationAsync(token);
    }

    private async Task CloseNotificationAsync(int token)
    {
        await Task.Delay(5000);

        // 期间若有新通知，token 已变化，不应关闭新的一条。
        if (token == _notificationToken)
        {
            IsNotificationOpen = false;
        }
    }

    private static string FirstLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "未知错误";
        }

        var line = text.Split('\n')[0].Trim();
        return line.Length > 120 ? $"{line[..120]}…" : line;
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
