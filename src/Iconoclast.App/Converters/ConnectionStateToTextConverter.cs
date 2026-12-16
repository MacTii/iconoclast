using System.Globalization;
using Avalonia.Data.Converters;
using Iconoclast.Domain.Devices;

namespace Iconoclast.App.Converters;

public sealed class ConnectionStateToTextConverter : IValueConverter
{
    // Bound to the whole device: an iPhone that is not authorized waits for "Trust", not for USB debugging.
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        Device device => Text(device),
        DeviceConnectionState state => Text(state),
        _ => "unknown state"
    };

    public static string Text(Device device) => device switch
    {
        { IsIphone: true, State: DeviceConnectionState.Unauthorized } => "not trusted yet: unlock it and tap Trust",
        { IsIphone: true } => "connected",
        _ => Text(device.State)
    };

    private static string Text(DeviceConnectionState state) => state switch
    {
        DeviceConnectionState.Online => "connected",
        DeviceConnectionState.Unauthorized => "USB debugging not authorized",
        DeviceConnectionState.Offline => "offline",
        _ => "unknown state"
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
