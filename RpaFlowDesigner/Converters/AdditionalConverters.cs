using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Converters;

/// <summary>布尔值转颜色（断点指示）</summary>
public class BoolToColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool b && b)
            return new SolidColorBrush(Colors.Red);
        return new SolidColorBrush(Colors.Transparent);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>字符串非空转可见性</summary>
public class StringNotEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => !string.IsNullOrEmpty(value as string) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>布尔值转箭头符号（展开/折叠）</summary>
public class BoolToArrowConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? "▼" : "▶";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>收藏状态转星号</summary>
public class FavoriteToStarConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is bool b && b ? "★" : "☆";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>空值转可见性</summary>
public class NullToVisibilityConverter : IValueConverter
{
    public bool ShowWhenNull { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isNull = value == null;
        return (isNull == ShowWhenNull) ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>列表/字符串为 null 或空时转可见性（用于区分空值 vs 有内容的下拉选项）</summary>
public class NullOrEmptyToVisibilityConverter : IValueConverter
{
    public bool ShowWhenEmpty { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isEmpty = value == null
                       || (value is string s && string.IsNullOrEmpty(s))
                       || (value is System.Collections.ICollection col && col.Count == 0);
        return (isEmpty == ShowWhenEmpty) ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>错误策略转可见性</summary>
public class ErrorStrategyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is ErrorHandlingStrategy strategy)
            return strategy == ErrorHandlingStrategy.Retry ? Visibility.Visible : Visibility.Collapsed;
        return Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>对象类型转字符串描述</summary>
public class NodeTypeToDescriptionConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is NodeType type)
        {
            return type switch
            {
                NodeType.Action => "动作节点",
                NodeType.Condition => "条件判断",
                NodeType.Loop => "循环节点",
                NodeType.SubProcess => "子流程",
                NodeType.Start => "起始节点",
                NodeType.End => "结束节点",
                NodeType.TryCatch => "异常捕获",
                NodeType.Parallel => "并行分支",
                _ => "未知"
            };
        }
        return "未知";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>节点类型转图标颜色</summary>
public class NodeTypeToColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is NodeType type)
        {
            return type switch
            {
                NodeType.Action => "#0078D4",
                NodeType.Condition => "#FF8C00",
                NodeType.Loop => "#107C10",
                NodeType.SubProcess => "#8661C5",
                NodeType.Start => "#107C10",
                NodeType.End => "#E81123",
                NodeType.TryCatch => "#E81123",
                NodeType.Parallel => "#0078D4",
                _ => "#666666"
            };
        }
        return "#666666";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>时长格式转换</summary>
public class MillisecondsToDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is long ms)
        {
            if (ms < 1000) return $"{ms}ms";
            if (ms < 60000) return $"{ms / 1000.0:F1}s";
            return $"{ms / 60000.0:F1}min";
        }
        return "0ms";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
