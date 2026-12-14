using System.Globalization;
using Avalonia.Data.Converters;
using Iconoclast.Domain.Changes;

namespace Iconoclast.App.Converters;

public sealed class ChangeActionToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ChangeAction.UninstallForUser => "Remove",
        ChangeAction.Reinstall => "Restore",
        ChangeAction.Disable => "Disable",
        ChangeAction.Enable => "Enable",
        ChangeAction.RevokePermission => "Revoke permission",
        ChangeAction.GrantPermission => "Grant permission",
        _ => value?.ToString() ?? string.Empty
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
