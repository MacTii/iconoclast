using System.Text;
using System.Text.RegularExpressions;

namespace Iconoclast.Infrastructure.Android;

// Building device shell command lines from data (file names, package names) safely. File names
// on a phone can contain anything, including "$(...)" and backticks, which the device's shell
// expands even inside double quotes; only single quotes make a value fully literal.
internal static partial class Shell
{
    // An embedded single quote is closed, escaped and reopened: it's -> 'it'\''s'.
    public static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    // Phones before Android 7 take at most 4096 bytes per command, and a longer one crashes the adb
    // server on the PC, which cuts off every connected phone.
    public const int MaxCommandBytes = 4000;

    // Leaves room for whatever the caller puts around the batch.
    private const int BatchBytes = 3500;
    private const int SeparatorBytes = 2;

    public static IEnumerable<IReadOnlyList<T>> Batches<T>(IEnumerable<T> items, Func<T, string> toCommandText)
    {
        var batch = new List<T>();
        var size = 0;
        foreach (var item in items)
        {
            var bytes = Encoding.UTF8.GetByteCount(toCommandText(item)) + SeparatorBytes;
            if (batch.Count > 0 && size + bytes > BatchBytes)
            {
                yield return batch;
                batch = [];
                size = 0;
            }
            batch.Add(item);
            size += bytes;
        }
        if (batch.Count > 0)
            yield return batch;
    }

    // Package names are interpolated unquoted into pm commands, and some arrive from outside
    // the device (the change log on disk), so anything outside Android's own package-name
    // alphabet is refused before it can reach a shell.
    public static string Package(string packageName) =>
        PackageNamePattern().IsMatch(packageName)
            ? packageName
            : throw new ArgumentException($"Not a valid Android package name: \"{packageName}\".", nameof(packageName));

    // Permission names share the package-name alphabet (android.permission.CAMERA).
    public static string Permission(string permission) =>
        PackageNamePattern().IsMatch(permission)
            ? permission
            : throw new ArgumentException($"Not a valid Android permission name: \"{permission}\".", nameof(permission));

    [GeneratedRegex(@"^[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)*$")]
    private static partial Regex PackageNamePattern();
}
