using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetStore.Services;

namespace WingetStore.ViewModels;

/// <summary>
/// 设置页视图模型：主题、安装默认值、并发与运维工具。
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly IInstallQueueService _queue;
    private readonly IWingetCliService _cli;
    private readonly IPackageService _packages;
    private readonly INotificationService _notification;
    private readonly ILogService _log;

    private bool _initializing;

    [ObservableProperty]
    private int _themeIndex;

    [ObservableProperty]
    private int _scopeIndex;

    [ObservableProperty]
    private bool _silentInstall;

    [ObservableProperty]
    private bool _confirmBeforeInstall = true;

    [ObservableProperty]
    private double _maxConcurrency = 1;

    [ObservableProperty]
    private string _wingetVersion = "尚未检测";

    [ObservableProperty]
    private bool _isWingetAvailable;

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private bool _hasChecked;

    [ObservableProperty]
    private string _appVersion = "1.0.0.0";

    [ObservableProperty]
    private string _wasdkVersion = "未知";

    [ObservableProperty]
    private string _logDirectory = string.Empty;

    public SettingsViewModel(
        ISettingsService settings,
        IInstallQueueService queue,
        IWingetCliService cli,
        IPackageService packages,
        INotificationService notification,
        ILogService log)
    {
        _settings = settings;
        _queue = queue;
        _cli = cli;
        _packages = packages;
        _notification = notification;
        _log = log;
    }

    /// <summary>主题选项。</summary>
    public ObservableCollection<string> ThemeOptions { get; } = new() { "跟随系统", "浅色", "深色" };

    /// <summary>默认安装范围选项。</summary>
    public ObservableCollection<string> ScopeOptions { get; } = new() { "自动选择", "当前用户", "所有用户" };

    /// <summary>是否检测过 winget，用于决定是否显示缺失提示。</summary>
    public bool IsWingetMissing => HasChecked && !IsWingetAvailable;

    /// <summary>从设置服务同步界面状态。</summary>
    public void Load()
    {
        _initializing = true;
        try
        {
            var current = _settings.Current;
            ThemeIndex = current.Theme switch
            {
                "Light" => 1,
                "Dark" => 2,
                _ => 0,
            };
            ScopeIndex = current.DefaultScope switch
            {
                "User" => 1,
                "Machine" => 2,
                _ => 0,
            };
            SilentInstall = current.SilentInstall;
            ConfirmBeforeInstall = current.ConfirmBeforeInstall;
            MaxConcurrency = current.MaxConcurrency;
            LogDirectory = _log.LogDirectory;
            AppVersion = ResolveAppVersion();
            WasdkVersion = ResolveWasdkVersion();
        }
        finally
        {
            _initializing = false;
        }
    }

    [RelayCommand]
    private async Task CheckWingetAsync()
    {
        IsChecking = true;
        try
        {
            var version = await _cli.GetWingetVersionAsync(CancellationToken.None).ConfigureAwait(true);
            IsWingetAvailable = version is not null;
            WingetVersion = version ?? "未检测到 winget";
        }
        catch (Exception ex)
        {
            _log.Error("检测 winget 失败", ex);
            IsWingetAvailable = false;
            WingetVersion = "未检测到 winget";
        }
        finally
        {
            IsChecking = false;
            HasChecked = true;
        }
    }

    [RelayCommand]
    private void OpenLogFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{_log.LogDirectory}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            _log.Error("打开日志目录失败", ex);
        }
    }

    [RelayCommand]
    private void ClearCache()
    {
        _packages.InvalidateCache();
        _notification.ShowInfo("缓存已清空", "详情与列表缓存已重置。");
    }

    partial void OnThemeIndexChanged(int value)
    {
        if (_initializing)
        {
            return;
        }

        var theme = value switch
        {
            1 => "Light",
            2 => "Dark",
            _ => "System",
        };

        _settings.Current.Theme = theme;
        App.ApplyTheme(theme);
        _ = SaveAsync();
    }

    partial void OnScopeIndexChanged(int value)
    {
        if (_initializing)
        {
            return;
        }

        _settings.Current.DefaultScope = value switch
        {
            1 => "User",
            2 => "Machine",
            _ => "Auto",
        };
        _ = SaveAsync();
    }

    partial void OnSilentInstallChanged(bool value)
    {
        if (_initializing)
        {
            return;
        }

        _settings.Current.SilentInstall = value;
        _ = SaveAsync();
    }

    partial void OnConfirmBeforeInstallChanged(bool value)
    {
        if (_initializing)
        {
            return;
        }

        _settings.Current.ConfirmBeforeInstall = value;
        _ = SaveAsync();
    }

    partial void OnMaxConcurrencyChanged(double value)
    {
        if (_initializing)
        {
            return;
        }

        var clamped = (int)Math.Clamp(Math.Round(value), 1, 30);
        _settings.Current.MaxConcurrency = clamped;
        _queue.MaxConcurrency = clamped;
        _ = SaveAsync();
    }

    partial void OnHasCheckedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsWingetMissing));
    }

    partial void OnIsWingetAvailableChanged(bool value)
    {
        OnPropertyChanged(nameof(IsWingetMissing));
    }

    private async Task SaveAsync()
    {
        try
        {
            await _settings.SaveAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Error("保存设置失败", ex);
        }
    }

    private static string ResolveAppVersion()
    {
        try
        {
            var version = Windows.ApplicationModel.Package.Current.Id.Version;
            return $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}";
        }
        catch
        {
            return typeof(App).Assembly.GetName().Version?.ToString() ?? "1.0.0.0";
        }
    }

    private static string ResolveWasdkVersion()
    {
        return typeof(Microsoft.UI.Xaml.Application).Assembly.GetName().Version?.ToString() ?? "未知";
    }
}
