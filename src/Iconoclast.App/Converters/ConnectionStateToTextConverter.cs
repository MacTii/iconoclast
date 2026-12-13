using System.Globalization;
using Avalonia.Data.Converters;
using Iconoclast.Domain.Devices;

namespace Iconoclast.App.Converters;

public sealed class ConnectionStateToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        DeviceConnectionState.Online => "podłączony",
        DeviceConnectionState.Unauthorized => "brak zgody na debugowanie",
        DeviceConnectionState.Offline => "offline",
        _ => "stan nieznany"
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
