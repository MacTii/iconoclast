using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Iconoclast.App.Converters;

// Colors a logcat line (threadtime format: "date time pid tid LEVEL tag: msg")
// by its priority letter, which is the fifth whitespace-separated token.
public sealed class LogLevelToBrushConverter : IValueConverter
{
    private static readonly IBrush Error = new SolidColorBrush(Color.Parse("#F28B82"));
    private static readonly IBrush Warn = new SolidColorBrush(Color.Parse("#FDD663"));
    private static readonly IBrush Info = new SolidColorBrush(Color.Parse("#81C995"));
    private static readonly IBrush Debug = new SolidColorBrush(Color.Parse("#8AB4F8"));
    private static readonly IBrush Default = new SolidColorBrush(Color.Parse("#C7C7C7"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string line)
            return Default;

        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var level = parts.Length >= 5 && parts[4].Length == 1 ? parts[4][0] : ' ';

        return level switch
        {
            'E' or 'F' => Error,
            'W' => Warn,
            'I' => Info,
            'D' or 'V' => Debug,
            _ => Default
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
