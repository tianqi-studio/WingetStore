using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WingetStore.Models;
using WingetStore.Services;

namespace WingetStore.ViewModels;

/// <summary>
/// 源管理视图模型：新增、刷新与删除 winget 源。
/// </summary>
public partial class SourcesViewModel : ObservableObject
{
    private readonly IPackageService _packages;
    private readonly IWingetCliService _cli;
    private readonly IDialogService _dialogs;
    private readonly INotificationService _notification;
    private readonly ILogService _log;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty;

    public SourcesViewModel(
        IPackageService packages,
        IWingetCliService cli,
        IDialogService dialogs,
        INotificationService notification,
        ILogService log)
    {
        _packages = packages;
        _cli = cli;
        _dialogs = dialogs;
        _notification = notification;
        _log = log;
    }

    /// <summary>源列表。</summary>
    public ObservableCollection<WingetSource> Sources { get; } = new();

    /// <summary>加载源列表。</summary>
    public async Task LoadAsync(bool forceRefresh)
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var sources = await _packages.GetSourcesAsync(forceRefresh, CancellationToken.None).ConfigureAwait(true);
            Sources.Clear();
            foreach (var source in sources)
            {
                source.RefreshCommand = RefreshSourceCommand;
                source.RemoveCommand = RemoveSourceCommand;
                Sources.Add(source);
            }

            IsEmpty = Sources.Count == 0;
        }
        catch (Exception ex)
        {
            _log.Error("加载源列表失败", ex);
            IsEmpty = Sources.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task RefreshListAsync()
    {
        await LoadAsync(true).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AddSourceAsync()
    {
        var input = await _dialogs.PromptAddSourceAsync().ConfigureAwait(true);
        if (input is null)
        {
            return;
        }

        var result = await _cli.SourceAddAsync(input.Value.Name, input.Value.Url, CancellationToken.None).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            _notification.ShowInfo("源已添加", $"{input.Value.Name} 已加入 winget 源列表。");
            _packages.InvalidateCache();
            await LoadAsync(true).ConfigureAwait(true);
            return;
        }

        await _dialogs
            .ShowErrorAsync("添加源失败", "winget 拒绝了该操作，详见下方输出。", result.CombinedOutput)
            .ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RefreshSourceAsync(WingetSource? source)
    {
        if (source is null)
        {
            return;
        }

        source.IsBusy = true;
        try
        {
            var result = await _cli.SourceUpdateAsync(source.Name, CancellationToken.None).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                _notification.ShowInfo("源已刷新", source.Name);
            }
            else
            {
                await _dialogs
                    .ShowErrorAsync("刷新源失败", $"源 {source.Name} 刷新失败。", result.CombinedOutput)
                    .ConfigureAwait(true);
            }
        }
        finally
        {
            source.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RemoveSourceAsync(WingetSource? source)
    {
        if (source is null)
        {
            return;
        }

        var confirmed = await _dialogs
            .ConfirmAsync("删除源", $"确定要删除源 {source.Name} 吗？删除后将无法从该源安装应用。", "删除", "取消")
            .ConfigureAwait(true);
        if (!confirmed)
        {
            return;
        }

        source.IsBusy = true;
        try
        {
            var result = await _cli.SourceRemoveAsync(source.Name, CancellationToken.None).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                _notification.ShowInfo("源已删除", source.Name);
                _packages.InvalidateCache();
                await LoadAsync(true).ConfigureAwait(true);
            }
            else
            {
                await _dialogs
                    .ShowErrorAsync("删除源失败", $"源 {source.Name} 删除失败。", result.CombinedOutput)
                    .ConfigureAwait(true);
            }
        }
        finally
        {
            source.IsBusy = false;
        }
    }
}
