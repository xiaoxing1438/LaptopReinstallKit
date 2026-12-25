using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace LaptopReinstallKit.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Visibility v && (Invert ? v != Visibility.Visible : v == Visibility.Visible);
}

public sealed class NavEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true && parameter is not null ? parameter.ToString()! : Binding.DoNothing;
    }
}

public sealed class NavVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class StatusToneToBrushConverter : IValueConverter
{
    public bool IsBackground { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var tone = value?.ToString() ?? "Neutral";
        var hex = (tone, IsBackground) switch
        {
            ("Success", true) => "#E7F6EC",
            ("Success", false) => "#16794B",
            ("Warning", true) => "#FFF4E5",
            ("Warning", false) => "#B25E09",
            ("Danger", true) => "#FDECEC",
            ("Danger", false) => "#C62828",
            ("Info", true) => "#EBF3FC",
            ("Info", false) => "#0067C0",
            (_, true) => "#F0F2F5",
            (_, false) => "#596370"
        };

        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
