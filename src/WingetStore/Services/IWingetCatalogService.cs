using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// winget COM API 目录服务，仅负责搜索与已安装列表。
/// 任何 COM 异常都会降级到 CLI，并可通过 <see cref="IsComAvailable"/> 观察状态。
/// </summary>
public interface IWingetCatalogService
{
    /// <summary>COM 链路当前是否可用。</summary>
    bool IsComAvailable { get; }

    /// <summary>按名称包含匹配搜索包。</summary>
    Task<IReadOnlyList<PackageSummary>> SearchAsync(string keyword, CancellationToken ct);

    /// <summary>获取本机已安装包（不含版本号）。</summary>
    Task<IReadOnlyList<PackageSummary>> GetInstalledAsync(CancellationToken ct);

    /// <summary>按包标识精确匹配。</summary>
    Task<PackageSummary?> FindByIdAsync(string id, CancellationToken ct);
}
