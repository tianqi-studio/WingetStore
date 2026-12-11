using System.ComponentModel;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WingetStore.Services;
using WingetStore.ViewModels;

namespace WingetStore;

/// <summary>
/// 应用外壳窗口：自定义标题栏、左侧导航、右侧队列抽屉与底部全局提示。
/// </summary>
public sealed partial class MainWindow : Window
{
    private const double DrawerWidth = 360;

    private readonly DispatcherQueueTimer _drawerTimer;
    private double _drawerCurrent;
    private double _drawerTarget;

    public MainWindow()
    {
        ViewModel = App.GetService<ShellViewModel>();
        InitializeComponent();

        Title = "WingetStore";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 840));

        try
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
        }
        catch
        {
            // 系统不支持 Mica 时保持默认背景。
        }

        _drawerTimer = DispatcherQueue.CreateTimer();
        _drawerTimer.Interval = TimeSpan.FromMilliseconds(16);
        _drawerTimer.Tick += OnDrawerTick;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += OnWindowClosed;

        var navigation = App.GetService<INavigationService>();
        navigation.Initialize(ContentFrame);
        navigation.Navigated += OnNavigated;

        NavView.SelectedItem = NavView.MenuItems[0];
        navigation.NavigateTo("home");
    }

    /// <summary>外壳视图模型。</summary>
    public ShellViewModel ViewModel { get; }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            ViewModel.NavigateCommand.Execute("settings");
            return;
        }

        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            ViewModel.NavigateCommand.Execute(tag);
        }
    }

    private void OnNavigated(object? sender, string pageKey)
    {
        SyncSelection(pageKey);
    }

    private void OnGlobalSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var keyword = args.QueryText?.Trim();
        if (string.IsNullOrEmpty(keyword))
        {
            return;
        }

        ViewModel.GlobalSearchText = keyword;
        ViewModel.SubmitGlobalSearchCommand.Execute(null);
        sender.Text = string.Empty;
    }

    private void SyncSelection(string pageKey)
    {
        if (pageKey == "settings")
        {
            if (!ReferenceEquals(NavView.SelectedItem, NavView.SettingsItem))
            {
                NavView.SelectedItem = NavView.SettingsItem;
            }

            return;
        }

        foreach (var entry in NavView.MenuItems)
        {
            if (entry is NavigationViewItem item &&
                item.Tag is string tag &&
                string.Equals(tag, pageKey, StringComparison.OrdinalIgnoreCase))
            {
                if (!ReferenceEquals(NavView.SelectedItem, item))
                {
                    NavView.SelectedItem = item;
                }

                return;
            }
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.IsQueueOpen))
        {
            _drawerTarget = ViewModel.IsQueueOpen ? DrawerWidth : 0;
            _drawerTimer.Start();
        }
    }

    private void OnDrawerTick(DispatcherQueueTimer sender, object args)
    {
        var diff = _drawerTarget - _drawerCurrent;
        if (Math.Abs(diff) < 1.5)
        {
            _drawerCurrent = _drawerTarget;
            ApplyDrawerWidth();
            sender.Stop();
            return;
        }

        _drawerCurrent += diff * 0.3;
        ApplyDrawerWidth();
    }

    private void ApplyDrawerWidth()
    {
        QueueColumn.Width = new GridLength(_drawerCurrent);
        QueuePanel.Opacity = Math.Clamp(_drawerCurrent / DrawerWidth, 0, 1);
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _drawerTimer.Stop();
        _drawerTimer.Tick -= OnDrawerTick;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }
}
