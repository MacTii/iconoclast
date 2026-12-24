using System.Globalization;
using Avalonia.Data.Converters;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Iconoclast.Domain.Security;

namespace Iconoclast.App.Converters;

// Turns a change-log entry into the History "Details" text: the target the user can act on,
// followed by the reason a partly failed change stopped.
public sealed class ChangeDetailsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not ChangeRecord record)
            return string.Empty;

        return string.Join(" · ", new[] { Target(record), record.Detail }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    // Some targets are bookkeeping for the undo: contact row ids, an app op with its old mode,
    // receiver class names. Those are shown as what they mean to the user.
    private static string? Target(ChangeRecord record) => record.Action switch
    {
        ChangeAction.AddContacts or ChangeAction.RemoveContacts or ChangeAction.AddPhotos or ChangeAction.RemovePhotos => null,
        ChangeAction.DenySpecialAccess or ChangeAction.RestoreSpecialAccess => SpecialAccessTitle(record.Target),
        ChangeAction.BlockBootStart or ChangeAction.AllowBootStart when record.Target is { } t =>
            t.Split(',').Length is var n && n == 1 ? "1 start-up receiver" : $"{n} start-up receivers",
        // The android.permission. prefix only pushes the name out of the column.
        ChangeAction.RevokePermission or ChangeAction.GrantPermission when record.Target is { } permission =>
            new AppPermission(permission, false, false, false).ShortName,
        _ => record.Target
    };

    private static string? SpecialAccessTitle(string? target)
    {
        var op = target?.Split('=')[0];
        return SpecialAccessKinds.AppOps.FirstOrDefault(kv => kv.Value.AppOp == op) is { Value.AppOp: not null } match
            ? SpecialAccessKinds.Title(match.Key)
            : op;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
