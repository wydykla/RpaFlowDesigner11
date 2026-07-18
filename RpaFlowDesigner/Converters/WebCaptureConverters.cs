using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RpaFlowDesigner.Converters;

/// <summary>bool → Visibility，true 时 Collapsed（与 BoolToVis 相反），用于「停止」按钮仅在捕捉中显示。</summary>
public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility v && v == Visibility.Visible;
}

/// <summary>对象是否为非空（非 null）→ bool，用于启用「捕捉结果」面板。</summary>
public class NullToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value != null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => null!;
}

/// <summary>bool → 文案：在线/离线。</summary>
public class OnlineTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? "已连接" : "未连接";
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => null!;
}

/// <summary>bool → 背景画刷：在线绿、离线灰红。</summary>
public class OnlineBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 160, 90))
                                 : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(170, 70, 70));
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => null!;
}

/// <summary>字符串相等判断 → bool（用于单选按钮 IsChecked 绑定到 SelectorType）。</summary>
public class StringEqualityToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string s && parameter is string p && string.Equals(s, p, StringComparison.OrdinalIgnoreCase);
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => null!;
}
