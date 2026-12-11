namespace WingetStore.Models;

/// <summary>
/// 包详情，聚合 winget show 与 show --versions 的解析结果。
/// </summary>
public sealed class PackageDetail
{
    /// <summary>winget 包标识。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>显示名称。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>发布者。</summary>
    public string Publisher { get; init; } = string.Empty;

    /// <summary>描述。</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>许可证。</summary>
    public string License { get; init; } = string.Empty;

    /// <summary>主页地址。</summary>
    public string Homepage { get; init; } = string.Empty;

    /// <summary>安装程序类型。</summary>
    public string InstallerType { get; init; } = string.Empty;

    /// <summary>最新版本号，来自 CLI。</summary>
    public string LatestVersion { get; init; } = string.Empty;

    /// <summary>来源标识。</summary>
    public string Source { get; init; } = "winget";

    /// <summary>可用版本列表，按 CLI 输出顺序排列。</summary>
    public IReadOnlyList<string> Versions { get; init; } = Array.Empty<string>();

    /// <summary>winget show 原始输出。</summary>
    public string RawText { get; init; } = string.Empty;

    /// <summary>字母头像文本。</summary>
    public string Initial => PackageSummary.BuildInitial(Name);
}
