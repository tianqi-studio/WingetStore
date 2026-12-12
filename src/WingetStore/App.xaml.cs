using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using WingetStore.Services;
using WingetStore.ViewModels;

namespace WingetStore;

/// <summary>
/// 应用入口，负责服务容器装配、主窗口创建与全局主题管理。
/// </summary>
public partial class App : Application
{
    private static IServiceProvider? _services;

    /// <summary>全局服务容器。</summary>
    public static IServiceProvider Services => _services
        ?? throw new InvalidOperationException("服务容器尚未初始化。");

    /// <summary>主窗口引用，供对话框、通知与主题切换使用。</summary>
    public static Window? MainWindow { get; private set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    private static void WriteStartupLog(string text)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WingetStore");
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                Path.Combine(directory, "startup.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {text}{Environment.NewLine}");
        }
        catch
        {
            // 崩溃日志写入失败时不再抛出，避免掩盖原始异常。
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        WriteStartupLog($"UnhandledException: {e.Message}{Environment.NewLine}{e.Exception}");
    }

    /// <summary>从容器解析指定服务。</summary>
    public static T GetService<T>() where T : notnull
    {
        return (T)Services.GetRequiredService(typeof(T));
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _services = ConfigureServices();
            MainWindow = new MainWindow();
            MainWindow.Activate();

            // 初始化涉及磁盘与网络访问，放到窗口显示之后异步执行，异常在方法内部消化。
            _ = InitializeAsync();
        }
        catch (Exception ex)
        {
            WriteStartupLog($"OnLaunched 失败：{ex}");
            throw;
        }
    }

    private static IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton<ILogService, LogService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IWingetCliService, WingetCliService>();
        services.AddSingleton<IWingetCatalogService, WingetCatalogService>();
        services.AddSingleton<IIconService, IconService>();
        services.AddSingleton<ITranslationService, TranslationService>();
        services.AddSingleton<IPackageService, PackageService>();
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IInstallQueueService, InstallQueueService>();

        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<SearchViewModel>();
        services.AddSingleton<InstalledViewModel>();
        services.AddSingleton<UpdatesViewModel>();
        services.AddSingleton<DetailViewModel>();
        services.AddSingleton<SourcesViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<QueueViewModel>();

        return services.BuildServiceProvider();
    }

    private static async Task InitializeAsync()
    {
        var log = GetService<ILogService>();
        try
        {
            var settings = GetService<ISettingsService>();
            await settings.LoadAsync();

            ApplyTheme(settings.Current.Theme);

            GetService<INotificationService>().Register();
            GetService<IInstallQueueService>().Start();

            await GetService<ShellViewModel>().InitializeAsync();
            log.Info("应用启动完成。");
        }
        catch (Exception ex)
        {
            log.Error("应用初始化失败", ex);
        }
    }

    /// <summary>按设置值切换全局主题，并同步标题栏按钮配色。</summary>
    public static void ApplyTheme(string theme)
    {
        if (MainWindow?.Content is not FrameworkElement root)
        {
            return;
        }

        root.RequestedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        var isDark = theme switch
        {
            "Dark" => true,
            "Light" => false,
            _ => Current.RequestedTheme == ApplicationTheme.Dark,
        };

        UpdateTitleBarColors(isDark);
    }

    /// <summary>同步标题栏按钮颜色，保证在浅色/深色背景下都清晰可见。</summary>
    public static void UpdateTitleBarColors(bool isDark)
    {
        if (MainWindow is null)
        {
            return;
        }

        var titleBar = MainWindow.AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonForegroundColor = isDark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        titleBar.ButtonInactiveForegroundColor = isDark
            ? Microsoft.UI.ColorHelper.FromArgb(160, 255, 255, 255)
            : Microsoft.UI.ColorHelper.FromArgb(160, 0, 0, 0);
        titleBar.ButtonHoverBackgroundColor = isDark
            ? Microsoft.UI.ColorHelper.FromArgb(36, 255, 255, 255)
            : Microsoft.UI.ColorHelper.FromArgb(36, 0, 0, 0);
        titleBar.ButtonHoverForegroundColor = isDark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        titleBar.ButtonPressedBackgroundColor = isDark
            ? Microsoft.UI.ColorHelper.FromArgb(56, 255, 255, 255)
            : Microsoft.UI.ColorHelper.FromArgb(56, 0, 0, 0);
        titleBar.ButtonPressedForegroundColor = isDark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
    }
}
