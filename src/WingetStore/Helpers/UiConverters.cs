using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using WingetStore.Models;

namespace WingetStore.Helpers;

/// <summary>布尔值转可见性。</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is true ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        return value is Visibility.Visible;
    }
}

/// <summary>布尔值取反后转可见性。</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is true ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        return value is not Visibility.Visible;
    }
}

/// <summary>队列任务状态转中文文案。</summary>
public sealed class JobStatusTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is InstallJobStatus status
            ? status switch
            {
                InstallJobStatus.Queued => "排队中",
                InstallJobStatus.Running => "正在执行",
                InstallJobStatus.Succeeded => "已完成",
                InstallJobStatus.Failed => "失败",
                InstallJobStatus.Canceled => "已取消",
                _ => string.Empty,
            }
            : string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        return InstallJobStatus.Queued;
    }
}

/// <summary>操作类型转中文文案。</summary>
public sealed class OperationTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is InstallOperation operation
            ? operation switch
            {
                InstallOperation.Install => "安装",
                InstallOperation.Upgrade => "升级",
                InstallOperation.Uninstall => "卸载",
                _ => "操作",
            }
            : string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        return InstallOperation.Install;
    }
}

/// <summary>空字符串时折叠元素，用于隐藏可选链接。</summary>
public sealed class EmptyStringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        return string.Empty;
    }
}

/// <summary>进度大于零时显示百分比文本。</summary>
public sealed class ProgressToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is double progress && progress > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        return 0d;
    }
}
