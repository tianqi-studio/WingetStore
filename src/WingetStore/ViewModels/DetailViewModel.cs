using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetStore.Models;
using WingetStore.Services;

namespace WingetStore.ViewModels;

/// <summary>详情页导航参数。</summary>
public sealed record DetailNavigationParameter(string Id, string? Source);

/// <summary>
/// 详情页视图模型：自拉详情、版本下拉、范围选择与安装/升级/卸载入口。
/// </summary>
public partial class DetailViewModel : ObservableObject
{
    private readonly IPackageService _packages;
    private readonly IInstallQueueService _queue;
    private readonly IDialogService _dialogs;
    private readonly ISettingsService _settings;
    private readonly ILogService _log;
    private readonly ITranslationService _translations;

    private string _packageId = string.Empty;
    private string? _source;

    [ObservableProperty]
    private PackageDetail? _detail;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isNotFound;

    [ObservableProperty]
    private bool _isInstalled;

    [ObservableProperty]
    private string _installedVersionText = "未安装";

    [ObservableProperty]
    private string _primaryActionText = "安装";

    [ObservableProperty]
    private int _selectedVersionIndex;

    [ObservableProperty]
    private int _selectedScopeIndex;

    [ObservableProperty]
    private bool _isSilent;

    [ObservableProperty]
    private bool _isForce;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>当前显示的简介文本，可能是原文或译文。</summary>
    [ObservableProperty]
    private string _descriptionText = string.Empty;

    /// <summary>是否正在请求翻译。</summary>
    [ObservableProperty]
    private bool _isTranslating;

    /// <summary>当前显示的是否为译文。</summary>
    [ObservableProperty]
    private bool _isTranslated;

    /// <summary>翻译按钮文案。</summary>
    public string TranslateButtonText => IsTranslated ? "显示原文" : "翻译简介";

    /// <summary>原文，用于切回。</summary>
    private string _originalDescription = string.Empty;

    public DetailViewModel(
        IPackageService packages,
        IInstallQueueService queue,
        IDialogService dialogs,
        ISettingsService settings,
        ILogService log,
        ITranslationService translations)
    {
        _packages = packages;
        _queue = queue;
        _dialogs = dialogs;
        _settings = settings;
        _log = log;
        _translations = translations;

        Scopes.Add("自动选择");
        Scopes.Add("当前用户");
        Scopes.Add("所有用户");
        Versions.Add("最新版本");
    }

    /// <summary>可选版本，第一项为最新版本。</summary>
    public ObservableCollection<string> Versions { get; } = new();

    /// <summary>安装范围选项。</summary>
    public ObservableCollection<string> Scopes { get; } = new();

    /// <summary>页面进入时按导航参数加载详情。</summary>
    public async Task InitializeAsync(object? parameter)
    {
        if (parameter is not DetailNavigationParameter navigation)
        {
            IsNotFound = true;
            return;
        }

        _packageId = navigation.Id;
        _source = navigation.Source;

        SelectedScopeIndex = _settings.Current.DefaultScope switch
        {
            "User" => 1,
            "Machine" => 2,
            _ => 0,
        };
        IsSilent = _settings.Current.SilentInstall;

        await LoadAsync().ConfigureAwait(true);
    }

    /// <summary>拉取详情与已安装状态。</summary>
    public async Task LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(_packageId))
        {
            return;
        }

        IsLoading = true;
        IsNotFound = false;

        try
        {
            var detail = await _packages.GetDetailAsync(_packageId, _source, CancellationToken.None).ConfigureAwait(true);
            if (detail is null)
            {
                IsNotFound = true;
                return;
            }

            Detail = detail;
            _originalDescription = detail.Description ?? string.Empty;
            DescriptionText = _originalDescription;
            IsTranslated = false;

            Versions.Clear();
            Versions.Add("最新版本");
            foreach (var version in detail.Versions)
            {
                Versions.Add(version);
            }

            if (SelectedVersionIndex >= Versions.Count)
            {
                SelectedVersionIndex = 0;
            }

            var installed = await _packages.GetInstalledAsync(false, CancellationToken.None).ConfigureAwait(true);
            var match = installed.FirstOrDefault(item =>
                string.Equals(item.Id, _packageId, StringComparison.OrdinalIgnoreCase));

            IsInstalled = match is not null;
            InstalledVersionText = match is null ? "未安装" : $"已安装版本 {match.Version}";
            PrimaryActionText = IsInstalled ? "升级" : "安装";
        }
        catch (Exception ex)
        {
            _log.Error($"加载详情失败：{_packageId}", ex);
            IsNotFound = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>翻译或还原简介。译文按包缓存，重复点击不会重复请求。</summary>
    [RelayCommand]
    private async Task TranslateAsync()
    {
        if (IsTranslating)
        {
            return;
        }

        if (IsTranslated)
        {
            DescriptionText = _originalDescription;
            IsTranslated = false;
            return;
        }

        if (string.IsNullOrWhiteSpace(_originalDescription))
        {
            return;
        }

        IsTranslating = true;

        try
        {
            var translated = await _translations
                .TranslateAsync(_originalDescription, _packageId, CancellationToken.None)
                .ConfigureAwait(true);

            if (string.IsNullOrWhiteSpace(translated) ||
                string.Equals(translated, _originalDescription, StringComparison.Ordinal))
            {
                await _dialogs
                    .ShowMessageAsync("无法翻译", "翻译服务暂时不可用，或当天配额已用完，请稍后重试。")
                    .ConfigureAwait(true);
                return;
            }

            DescriptionText = translated;
            IsTranslated = true;
        }
        catch (Exception ex)
        {
            _log.Warn($"翻译简介失败：{_packageId}，{ex.Message}");
            await _dialogs
                .ShowMessageAsync("无法翻译", "网络或翻译服务异常，请稍后重试。")
                .ConfigureAwait(true);
        }
        finally
        {
            IsTranslating = false;
        }
    }

    partial void OnIsTranslatedChanged(bool value)
    {
        OnPropertyChanged(nameof(TranslateButtonText));
    }

    [RelayCommand]
    private async Task PrimaryActionAsync()
    {
        if (Detail is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var version = SelectedVersionIndex > 0 && SelectedVersionIndex < Versions.Count
                ? Versions[SelectedVersionIndex]
                : null;

            var scope = SelectedScopeIndex switch
            {
                1 => "user",
                2 => "machine",
                _ => null,
            };

            if (!IsInstalled && _settings.Current.ConfirmBeforeInstall)
            {
                var confirmed = await _dialogs
                    .ConfirmAsync("安装确认", $"确定要安装 {Detail.Name} 吗？", "安装", "取消")
                    .ConfigureAwait(true);
                if (!confirmed)
                {
                    return;
                }
            }

            var job = new InstallJob
            {
                PackageId = Detail.Id,
                PackageName = Detail.Name,
                Operation = IsInstalled ? InstallOperation.Upgrade : InstallOperation.Install,
                Source = Detail.Source,
                Version = version,
                Scope = scope,
                Silent = IsSilent,
                Force = IsForce,
            };

            if (_queue.Enqueue(job) is null)
            {
                await _dialogs
                    .ShowMessageAsync("已在队列中", "该应用已有未完成的任务，请在队列中查看进度。")
                    .ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _log.Error("提交安装任务失败", ex);
            await _dialogs.ShowErrorAsync("操作失败", "无法提交安装任务。", ex.Message).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UninstallAsync()
    {
        if (Detail is null || IsBusy || !IsInstalled)
        {
            return;
        }

        var confirmed = await _dialogs
            .ConfirmAsync("卸载确认", $"确定要卸载 {Detail.Name} 吗？", "卸载", "取消")
            .ConfigureAwait(true);
        if (!confirmed)
        {
            return;
        }

        var job = new InstallJob
        {
            PackageId = Detail.Id,
            PackageName = Detail.Name,
            Operation = InstallOperation.Uninstall,
            Silent = true,
        };

        if (_queue.Enqueue(job) is null)
        {
            await _dialogs
                .ShowMessageAsync("已在队列中", "该应用已有未完成的任务，请在队列中查看进度。")
                .ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task OpenHomepageAsync()
    {
        if (Detail is null || string.IsNullOrWhiteSpace(Detail.Homepage))
        {
            return;
        }

        if (Uri.TryCreate(Detail.Homepage, UriKind.Absolute, out var uri))
        {
            await Windows.System.Launcher.LaunchUriAsync(uri);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        _packages.InvalidateCache();
        await LoadAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task CopyRawAsync()
    {
        if (Detail is null)
        {
            return;
        }

        await _dialogs
            .ShowErrorAsync("原始信息", $"{Detail.Name} 的 winget show 输出", Detail.RawText)
            .ConfigureAwait(true);
    }
}
