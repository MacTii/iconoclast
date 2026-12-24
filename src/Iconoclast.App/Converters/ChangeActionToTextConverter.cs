using System.Globalization;
using Avalonia.Data.Converters;
using Iconoclast.Domain.Changes;

namespace Iconoclast.App.Converters;

public sealed class ChangeActionToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ChangeAction action ? Text(action) : value?.ToString() ?? string.Empty;

    public static string Text(ChangeAction action) => action switch
    {
        ChangeAction.UninstallForUser => "Remove",
        ChangeAction.Reinstall => "Restore",
        ChangeAction.Disable => "Disable",
        ChangeAction.Enable => "Enable",
        ChangeAction.RevokePermission => "Revoke permission",
        ChangeAction.GrantPermission => "Grant permission",
        ChangeAction.Install => "Install",
        ChangeAction.Update => "Update",
        ChangeAction.Uninstall => "Uninstall",
        ChangeAction.RestrictBackgroundData => "Restrict background data",
        ChangeAction.AddContacts => "Add contacts",
        ChangeAction.RemoveContacts => "Remove added contacts",
        ChangeAction.DeleteFiles => "Delete files",
        ChangeAction.RestoreFiles => "Restore deleted files",
        ChangeAction.AllowBackgroundData => "Allow background data",
        ChangeAction.DenySpecialAccess => "Turn off special access",
        ChangeAction.RestoreSpecialAccess => "Restore special access",
        ChangeAction.BlockBootStart => "Stop starting with phone",
        ChangeAction.AllowBootStart => "Start with phone again",
        ChangeAction.AddPhotos => "Add photos",
        ChangeAction.RemovePhotos => "Remove added photos",
        _ => action.ToString()
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
