using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// 聚合 COM 与 CLI 两个数据源，对外只暴露领域模型，并负责详情缓存。
/// </summary>
public interface IPackageService
{
    /// <summary>当前是否仍在使用 COM 链路（false 表示已全程降级到 CLI）。</summary>
    bool IsComMode { get; }

    /// <summary>COM 降级时触发，参数为降级原因。</summary>
    event EventHandler<string>? ComFallbackOccurred;

    /// <summary>搜索包，source 为空表示默认源。</summary>
    Task<IReadOnlyList<PackageSummary>> SearchAsync(string keyword, string? source, CancellationToken ct);

    /// <summary>按标识精确查找单个包。</summary>
    Task<PackageSummary?> FindByIdAsync(string id, CancellationToken ct);

    /// <summary>获取已安装列表，forceRefresh 为 true 时跳过缓存。</summary>
    Task<IReadOnlyList<InstalledPackage>> GetInstalledAsync(bool forceRefresh, CancellationToken ct);

    /// <summary>获取可升级列表，forceRefresh 为 true 时跳过缓存。</summary>
    Task<IReadOnlyList<UpgradeItem>> GetUpgradesAsync(bool forceRefresh, CancellationToken ct);

    /// <summary>获取详情，内部缓存 5 分钟。</summary>
    Task<PackageDetail?> GetDetailAsync(string id, string? source, CancellationToken ct);

    /// <summary>获取指定包的可用版本列表。</summary>
    Task<IReadOnlyList<string>> GetVersionsAsync(string id, CancellationToken ct);

    /// <summary>获取源列表。</summary>
    Task<IReadOnlyList<WingetSource>> GetSourcesAsync(bool forceRefresh, CancellationToken ct);

    /// <summary>清空全部内存缓存。</summary>
    void InvalidateCache();
}
