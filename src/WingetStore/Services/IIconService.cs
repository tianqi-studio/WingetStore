namespace WingetStore.Services;

/// <summary>
/// 应用图标解析：已安装包优先本地提取，未安装包尝试网络获取，均失败时由界面回落首字母。
/// </summary>
public interface IIconService
{
    /// <summary>
    /// 获取图标文件（PNG）的本地绝对路径。
    /// 返回 null 表示没有可用图标，调用方应显示首字母占位。
    /// </summary>
    /// <param name="packageId">winget 包标识。</param>
    /// <param name="displayName">包显示名称，用于匹配注册表条目。</param>
    /// <param name="isInstalled">是否已安装，决定是否尝试本地提取。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string?> GetIconAsync(string packageId, string displayName, bool isInstalled, CancellationToken ct);

    /// <summary>清空内存中的失败标记，任务完成后可重新尝试。</summary>
    void ResetCache();
}
