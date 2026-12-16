using System.Globalization;
using Avalonia.Data.Converters;
using Iconoclast.Domain.Changes;

namespace Iconoclast.App.Converters;

// Turns a change-log entry into the History "Details" text: the target the user can act on,
// followed by the reason a partly failed change stopped.
public sealed class ChangeDetailsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not ChangeRecord record)
            return string.Empty;

        var target = ShowsTarget(record.Action) ? record.Target : null;
        return string.Join(" · ", new[] { target, record.Detail }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    // Contact entries store the phone's internal row ids, which mean nothing to the user.
    private static bool ShowsTarget(ChangeAction action)
        => action is not (ChangeAction.AddContacts or ChangeAction.RemoveContacts);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
