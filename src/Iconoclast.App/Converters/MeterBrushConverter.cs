using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Iconoclast.App.Converters;

/// Tints a meter bar amber on warning and red on critical, leaving the healthy state to the
/// theme accent (returns UnsetValue). ConverterParameter picks the semantics:
///   "good-high" — a high value is healthy, e.g. battery level (low is bad);
///   "good-low"  — a low value is healthy, e.g. storage used (high is bad).
/// RAM is deliberately not wired up: Android keeps memory near-full by design, so a high
/// "used" figure is normal there, not a health signal.
public sealed class MeterBrushConverter : IValueConverter
{
    // Healthy returns the accent explicitly rather than UnsetValue: relying on the fallback made
    // one ProgressBar's indicator resolve to black instead of the theme accent.
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#0078D4"));
    private static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#FDD663"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#F28B82"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not double pct)
            return Accent;

        return (parameter as string) == "good-high"
            ? pct switch { <= 10 => Red, <= 25 => Amber, _ => Accent }
            : pct switch { >= 93 => Red, >= 85 => Amber, _ => Accent };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
