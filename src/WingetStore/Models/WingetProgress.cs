namespace WingetStore.Models;

/// <summary>
/// CLI 执行过程中的进度快照。解析不到百分比时 Percent 为 null，界面保持不确定进度。
/// </summary>
public sealed class WingetProgress
{
    /// <summary>百分比，0 到 100；无法解析时为 null。</summary>
    public double? Percent { get; init; }

    /// <summary>状态说明文本，取 CLI 当前输出行。</summary>
    public string StatusText { get; init; } = string.Empty;

    /// <summary>体积说明，例如 “12.5 MB / 80.0 MB”。</summary>
    public string ByteText { get; init; } = string.Empty;

    /// <summary>是否应显示不确定进度条。</summary>
    public bool IsIndeterminate => Percent is null;
}
