using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace WingetStore.Services;

/// <summary>
/// Windows App SDK 通知实现。未打包运行时注册会失败，此处静默忽略。
/// </summary>
public sealed class NotificationService : INotificationService
{
    private readonly ILogService _log;
    private bool _registered;

    public NotificationService(ILogService log)
    {
        _log = log;
    }

    public void Register()
    {
        if (_registered)
        {
            return;
        }

        try
        {
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex)
        {
            _log.Warn($"通知通道注册失败，将跳过 Toast：{ex.Message}");
        }
    }

    public void ShowInstalled(string packageName)
    {
        Show("安装完成", packageName);
    }

    public void ShowFailed(string packageName, string reason)
    {
        Show("操作失败", $"{packageName}：{reason}");
    }

    public void ShowInfo(string title, string message)
    {
        Show(title, message);
    }

    private void Show(string title, string message)
    {
        if (!_registered)
        {
            return;
        }

        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .BuildNotification();

            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            _log.Warn($"Toast 发送失败：{ex.Message}");
        }
    }
}
