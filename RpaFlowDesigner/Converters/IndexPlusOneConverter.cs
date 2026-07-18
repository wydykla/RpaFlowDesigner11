using System.Globalization;
using System.Windows.Data;

namespace RpaFlowDesigner.Converters;

/// <summary>把 ItemsControl.AlternationIndex（从0开始）加1，用于显示从1开始的步骤序号</summary>
public class IndexPlusOneConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int index) return (index + 1).ToString();
        return "1";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
