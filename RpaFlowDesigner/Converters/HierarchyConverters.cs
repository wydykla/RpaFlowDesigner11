using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RpaFlowDesigner.Converters;

/// <summary>
/// 把块的嵌套层级（IndentLevel，从 0 开始）换算成左侧缩进的 Thickness。
/// ConverterParameter 格式为 "leftBase,top,right,bottom"，其中 leftBase 会再加上 level*Step。
/// 用于在顺序流程里把 If / 循环等块按嵌套层级「一层一层」缩进显示。
/// </summary>
public class LevelToThicknessConverter : IValueConverter
{
    private const double Step = 22;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        int level = value is int i ? i : 0;
        double leftBase = 0, top = 0, right = 0, bottom = 0;
        if (parameter is string s)
        {
            var parts = s.Split(',');
            if (parts.Length == 4)
            {
                double.TryParse(parts[0], out leftBase);
                double.TryParse(parts[1], out top);
                double.TryParse(parts[2], out right);
                double.TryParse(parts[3], out bottom);
            }
        }
        return new Thickness(leftBase + level * Step, top, right, bottom);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>折叠状态 → 指示箭头：折叠(收起)显示 ▶，展开(展开)显示 ▼。</summary>
public class CollapseChevronConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? "▶" : "▼";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
