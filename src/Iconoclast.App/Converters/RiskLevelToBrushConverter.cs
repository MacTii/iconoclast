using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Iconoclast.Domain.Applications;

namespace Iconoclast.App.Converters;

public sealed class RiskLevelToBrushConverter : IValueConverter
{
    private static readonly IBrush Recommended = new SolidColorBrush(Color.Parse("#4CAF50"));
    private static readonly IBrush Advanced = new SolidColorBrush(Color.Parse("#FFC107"));
    private static readonly IBrush Expert = new SolidColorBrush(Color.Parse("#FF9800"));
    private static readonly IBrush Unsafe = new SolidColorBrush(Color.Parse("#F44336"));
    private static readonly IBrush Unknown = new SolidColorBrush(Color.Parse("#9E9E9E"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        RiskLevel.Recommended => Recommended,
        RiskLevel.Advanced => Advanced,
        RiskLevel.Expert => Expert,
        RiskLevel.Unsafe => Unsafe,
        _ => Unknown
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
