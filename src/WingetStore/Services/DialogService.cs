using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace WingetStore.Services;

/// <summary>
/// ContentDialog 封装。所有对话框串行显示，避免同屏多个 ContentDialog 抛异常。
/// </summary>
public sealed class DialogService : IDialogService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILogService _log;

    public DialogService(ILogService log)
    {
        _log = log;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primaryButtonText, string closeButtonText)
    {
        var result = await ShowDialogAsync(dialog =>
        {
            dialog.Title = title;
            dialog.Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0),
            };
            dialog.PrimaryButtonText = primaryButtonText;
            dialog.CloseButtonText = closeButtonText;
            dialog.DefaultButton = ContentDialogButton.Close;
        }).ConfigureAwait(true);

        return result == ContentDialogResult.Primary;
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        await ShowDialogAsync(dialog =>
        {
            dialog.Title = title;
            dialog.Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0),
            };
            dialog.CloseButtonText = "关闭";
            dialog.DefaultButton = ContentDialogButton.Close;
        }).ConfigureAwait(true);
    }

    public async Task ShowErrorAsync(string title, string message, string detail)
    {
        var detailBox = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(detail) ? "（无输出）" : detail,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"),
            MaxHeight = 280,
            MinHeight = 120,
        };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(detailBox);

        var result = await ShowDialogAsync(dialog =>
        {
            dialog.Title = title;
            dialog.Content = panel;
            dialog.PrimaryButtonText = "复制日志";
            dialog.CloseButtonText = "关闭";
            dialog.DefaultButton = ContentDialogButton.Close;
        }).ConfigureAwait(true);

        if (result == ContentDialogResult.Primary)
        {
            CopyToClipboard(detail);
        }
    }

    public async Task<(string Name, string Url)?> PromptAddSourceAsync()
    {
        var nameBox = new TextBox
        {
            Header = "源名称",
            PlaceholderText = "例如 winget",
            Margin = new Thickness(0, 4, 0, 0),
        };

        var urlBox = new TextBox
        {
            Header = "源地址",
            PlaceholderText = "https://example.com/api",
            Margin = new Thickness(0, 4, 0, 0),
        };

        var errorText = new TextBlock
        {
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = "名称与地址均为必填，地址需以 http:// 或 https:// 开头。",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        panel.Children.Add(nameBox);
        panel.Children.Add(urlBox);
        panel.Children.Add(errorText);

        var confirmed = false;
        var dialog = CreateDialog();
        dialog.Title = "添加源";
        dialog.Content = panel;
        dialog.PrimaryButtonText = "添加";
        dialog.CloseButtonText = "取消";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var name = nameBox.Text.Trim();
            var url = urlBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(name))
            {
                errorText.Text = "请填写源名称。";
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
                return;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                errorText.Text = "源地址必须是合法的 http 或 https 链接。";
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
                return;
            }

            confirmed = true;
        };

        await _gate.WaitAsync().ConfigureAwait(true);
        try
        {
            await dialog.ShowAsync();
        }
        finally
        {
            _gate.Release();
        }

        return confirmed ? (nameBox.Text.Trim(), urlBox.Text.Trim()) : null;
    }

    private async Task<ContentDialogResult> ShowDialogAsync(Action<ContentDialog> configure)
    {
        await _gate.WaitAsync().ConfigureAwait(true);
        try
        {
            var dialog = CreateDialog();
            configure(dialog);
            return await dialog.ShowAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private ContentDialog CreateDialog()
    {
        return new ContentDialog
        {
            XamlRoot = ResolveXamlRoot(),
        };
    }

    private static XamlRoot ResolveXamlRoot()
    {
        var root = App.MainWindow?.Content?.XamlRoot;
        if (root is null)
        {
            throw new InvalidOperationException("主窗口尚未就绪，无法显示对话框。");
        }

        return root;
    }

    private void CopyToClipboard(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            _log.Warn($"复制日志失败：{ex.Message}");
        }
    }
}
