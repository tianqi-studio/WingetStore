using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WingetStore.Models;

namespace WingetStore.Controls;

/// <summary>
/// 推荐卡片控件。通过依赖属性接收包摘要，属性变化时刷新 x:Bind。
/// </summary>
public sealed partial class PackageCard : UserControl
{
    public static readonly DependencyProperty PackageProperty = DependencyProperty.Register(
        nameof(Package),
        typeof(PackageSummary),
        typeof(PackageCard),
        new PropertyMetadata(null, OnPackageChanged));

    public PackageCard()
    {
        InitializeComponent();
    }

    /// <summary>卡片绑定的包摘要。</summary>
    public PackageSummary? Package
    {
        get => (PackageSummary?)GetValue(PackageProperty);
        set => SetValue(PackageProperty, value);
    }

    private static void OnPackageChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PackageCard card)
        {
            card.Bindings.Update();
        }
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (Application.Current.Resources.TryGetValue("CardBackgroundFillColorSecondaryBrush", out var value) &&
            value is Brush brush)
        {
            CardBorder.Background = brush;
        }
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (Application.Current.Resources.TryGetValue("CardBackgroundFillColorDefaultBrush", out var value) &&
            value is Brush brush)
        {
            CardBorder.Background = brush;
        }
    }
}
