using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SystemMonitor;

/// <summary>
/// 设计宽度（RootGrid 布局宽，缩放前）≥ Threshold 视为宽屏。
/// 620 而非 720：整页等比缩放的系数由「宽/高哪个更不够」决定，
/// 高窄窗口（如 974×1020）设计宽度常落在 620–720 之间；阈值取 720 时
/// 会出现「顶栏按宽显示、卡片仍按窄布局」的半宽割裂态（右侧大片留白）。
/// </summary>
public sealed class WideFlagConverter : IValueConverter
{
    public const double Threshold = 620;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is double d && d >= Threshold;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>parameter="窄|宽" 两个整数，按设计宽度切换（UniformGrid Rows/Columns）。</summary>
public sealed class WideIntConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "2|4").Split('|');
        bool wide = value is double d && d >= WideFlagConverter.Threshold;
        return int.Parse(parts[wide ? 1 : 0], CultureInfo.InvariantCulture);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>parameter="窄 宽"，token: star/auto/zero → GridLength（列宽随宽屏切换）。</summary>
public sealed class WideLenConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "star star").Split(' ');
        bool wide = value is double d && d >= WideFlagConverter.Threshold;
        return Parse(parts[wide ? 1 : 0]);
    }

    private static GridLength Parse(string t) => t switch
    {
        "auto" => GridLength.Auto,
        "zero" => new GridLength(0),
        _ => new GridLength(1, GridUnitType.Star),
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}