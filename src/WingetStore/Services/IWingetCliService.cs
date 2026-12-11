using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// winget 命令执行结果。
/// </summary>
public sealed class WingetResult
{
    /// <summary>进程退出码。</summary>
    public int ExitCode { get; init; }

    /// <summary>是否因取消而终止。</summary>
    public bool IsCanceled { get; init; }

    /// <summary>标准输出全文。</summary>
    public string StdOut { get; init; } = string.Empty;

    /// <summary>标准错误全文。</summary>
    public string StdErr { get; init; } = string.Empty;

    /// <summary>实际执行的命令行，便于排错。</summary>
    public string CommandLine { get; init; } = string.Empty;

    /// <summary>是否成功：未取消且退出码为 0。</summary>
    public bool IsSuccess => !IsCanceled && ExitCode == 0;

    /// <summary>合并输出，优先保证错误信息可见。</summary>
    public string CombinedOutput => string.IsNullOrWhiteSpace(StdErr)
        ? StdOut
        : $"{StdOut}{Environment.NewLine}{StdErr}";
}

/// <summary>
/// winget CLI 统一入口，封装详情、安装、卸载、升级、源管理与导入导出。
/// </summary>
public interface IWingetCliService
{
    /// <summary>执行任意 winget 命令，自动追加 --disable-interactivity。</summary>
    Task<WingetResult> RunAsync(IReadOnlyList<string> args, IProgress<WingetProgress>? progress, CancellationToken ct);

    /// <summary>兜底搜索：search {keyword} --source {source}。</summary>
    Task<IReadOnlyList<PackageSummary>> SearchFallbackAsync(string keyword, string source, CancellationToken ct);

    /// <summary>查询详情：show --id {id} --exact --source {source}。</summary>
    Task<PackageDetail?> ShowAsync(string id, string? source, CancellationToken ct);

    /// <summary>查询版本列表：show --id {id} --exact --versions --source {source}。</summary>
    Task<IReadOnlyList<string>> GetVersionsAsync(string id, string? source, CancellationToken ct);

    /// <summary>安装：install --id {id} --exact --source {source} ...</summary>
    Task<WingetResult> InstallAsync(string id, string? source, string? version, string? scope, bool silent, bool force, IProgress<WingetProgress>? progress, CancellationToken ct);

    /// <summary>升级：upgrade --id {id} --exact ...</summary>
    Task<WingetResult> UpgradeAsync(string id, string? version, bool silent, bool force, IProgress<WingetProgress>? progress, CancellationToken ct);

    /// <summary>卸载：uninstall --id {id} --exact --silent。</summary>
    Task<WingetResult> UninstallAsync(string id, IProgress<WingetProgress>? progress, CancellationToken ct);

    /// <summary>可升级列表：upgrade --include-unknown。</summary>
    Task<IReadOnlyList<UpgradeItem>> ListUpgradesAsync(CancellationToken ct);

    /// <summary>已安装列表：list（补充 COM 无法提供的版本与来源）。</summary>
    Task<IReadOnlyList<InstalledPackage>> ListInstalledAsync(CancellationToken ct);

    /// <summary>源列表：source list。</summary>
    Task<IReadOnlyList<WingetSource>> SourceListAsync(CancellationToken ct);

    /// <summary>新增源：source add -n {name} -a {url}。</summary>
    Task<WingetResult> SourceAddAsync(string name, string url, CancellationToken ct);

    /// <summary>删除源：source remove -n {name}。</summary>
    Task<WingetResult> SourceRemoveAsync(string name, CancellationToken ct);

    /// <summary>刷新源：source update {name}。</summary>
    Task<WingetResult> SourceUpdateAsync(string name, CancellationToken ct);

    /// <summary>导出：export -o {path}。</summary>
    Task<WingetResult> ExportAsync(string path, CancellationToken ct);

    /// <summary>导入：import -i {path}。</summary>
    Task<WingetResult> ImportAsync(string path, CancellationToken ct);

    /// <summary>查询 winget 版本号：--version。</summary>
    Task<string?> GetWingetVersionAsync(CancellationToken ct);
}
