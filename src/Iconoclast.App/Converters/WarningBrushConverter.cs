using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Iconoclast.App.Converters;

// True paints text in the warning red used across the app; false leaves the theme's colour.
public sealed class WarningBrushConverter : IValueConverter
{
    private static readonly IBrush Warning = new SolidColorBrush(Color.Parse("#EF9A9A"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Warning : Avalonia.AvaloniaProperty.UnsetValue;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
