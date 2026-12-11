namespace WingetStore.Services;

/// <summary>
/// 对话框服务，统一封装 ContentDialog，视图层不得直接创建对话框。
/// </summary>
public interface IDialogService
{
    /// <summary>显示确认对话框，返回用户是否点击主按钮。</summary>
    Task<bool> ConfirmAsync(string title, string message, string primaryButtonText, string closeButtonText);

    /// <summary>显示单按钮提示对话框。</summary>
    Task ShowMessageAsync(string title, string message);

    /// <summary>显示错误详情，detail 通常为 stderr 原文。</summary>
    Task ShowErrorAsync(string title, string message, string detail);

    /// <summary>弹出添加源表单，返回名称与地址；用户取消时返回 null。</summary>
    Task<(string Name, string Url)?> PromptAddSourceAsync();
}
