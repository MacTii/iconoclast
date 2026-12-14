using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Iconoclast.App.Converters;

/// Colors the few specification values that carry a security judgement — green when the
/// setting is the hardened one, amber when it warrants attention, red when compromised —
/// and leaves every other value to the default text colour (returns UnsetValue).
public sealed class SpecValueBrushConverter : IMultiValueConverter
{
    private static readonly IBrush Green = new SolidColorBrush(Color.Parse("#81C995"));
    private static readonly IBrush Amber = new SolidColorBrush(Color.Parse("#FDD663"));
    private static readonly IBrush Red = new SolidColorBrush(Color.Parse("#F28B82"));

    public object Convert(IList<object?> values, System.Type targetType, object? parameter, CultureInfo culture)
    {
        var label = values.Count > 0 ? values[0] as string : null;
        var value = values.Count > 1 ? values[1] as string : null;
        if (label is null || value is null)
            return AvaloniaProperty.UnsetValue;

        const System.StringComparison ic = System.StringComparison.OrdinalIgnoreCase;
        return label switch
        {
            "SELinux" => value.Equals("Enforcing", ic) ? Green : Amber,
            "Secure boot" => value.StartsWith("Locked", ic) ? Green
                           : value.StartsWith("Compromised", ic) ? Red : Amber,
            "Encryption" => value.StartsWith("Encrypted", ic) ? Green : Amber,
            _ => AvaloniaProperty.UnsetValue
        };
    }
}
