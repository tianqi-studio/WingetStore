using WingetStore.Models;

namespace WingetStore.Services;

/// <summary>
/// 设置读写服务，持久化到 %LOCALAPPDATA%\WingetStore\settings.json。
/// </summary>
public interface ISettingsService
{
    /// <summary>当前设置实例，修改后需调用 <see cref="SaveAsync"/> 落盘。</summary>
    AppSettings Current { get; }

    /// <summary>从磁盘加载设置，文件不存在时使用默认值。</summary>
    Task LoadAsync();

    /// <summary>将当前设置写入磁盘。</summary>
    Task SaveAsync();

    /// <summary>设置保存成功后触发。</summary>
    event EventHandler? Changed;
}
