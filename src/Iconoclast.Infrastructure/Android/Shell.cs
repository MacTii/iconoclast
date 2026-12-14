using System.Text.RegularExpressions;

namespace Iconoclast.Infrastructure.Android;

// Building device shell command lines from data (file names, package names) safely. File names
// on a phone can contain anything, including "$(...)" and backticks, which the device's shell
// expands even inside double quotes; only single quotes make a value fully literal.
internal static partial class Shell
{
    // An embedded single quote is closed, escaped and reopened: it's -> 'it'\''s'.
    public static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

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
