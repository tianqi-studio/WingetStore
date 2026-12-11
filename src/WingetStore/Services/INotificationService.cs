namespace WingetStore.Services;

/// <summary>
/// Toast 通知服务，基于 Windows App SDK 的 AppNotificationManager。
/// </summary>
public interface INotificationService
{
    /// <summary>注册通知通道，未打包运行时会静默失败。</summary>
    void Register();

    /// <summary>安装完成通知。</summary>
    void ShowInstalled(string packageName);

    /// <summary>安装失败通知。</summary>
    void ShowFailed(string packageName, string reason);

    /// <summary>通用提示通知。</summary>
    void ShowInfo(string title, string message);
}
