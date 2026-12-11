namespace WingetStore.Models;

/// <summary>
/// 应用设置，持久化到 %LOCALAPPDATA%\WingetStore\settings.json。
/// </summary>
public sealed class AppSettings
{
    /// <summary>主题：System、Light 或 Dark。</summary>
    public string Theme { get; set; } = "System";

    /// <summary>默认安装范围：Auto、User 或 Machine。</summary>
    public string DefaultScope { get; set; } = "Auto";

    /// <summary>是否默认静默安装。</summary>
    public bool SilentInstall { get; set; }

    /// <summary>队列最大并发数，取值 1 到 3。</summary>
    public int MaxConcurrency { get; set; } = 1;

    /// <summary>安装前是否弹出确认对话框。</summary>
    public bool ConfirmBeforeInstall { get; set; } = true;

    /// <summary>最近一次搜索使用的源名称。</summary>
    public string LastSearchSource { get; set; } = "全部源";

    /// <summary>创建一份副本，避免调用方直接改动持久化实例。</summary>
    public AppSettings Clone()
    {
        return new AppSettings
        {
            Theme = Theme,
            DefaultScope = DefaultScope,
            SilentInstall = SilentInstall,
            MaxConcurrency = MaxConcurrency,
            ConfirmBeforeInstall = ConfirmBeforeInstall,
            LastSearchSource = LastSearchSource,
        };
    }
}
