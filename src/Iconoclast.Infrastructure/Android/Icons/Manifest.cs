namespace Iconoclast.Infrastructure.Android.Icons;

// Lookups on a parsed AndroidManifest.xml.
internal static class Manifest
{
    private const string LauncherCategory = "android.intent.category.LAUNCHER";

    // An app-level attribute such as android:icon or android:label. The <application> value is
    // the app's own identity; when it is missing we fall back to what the launcher activity
    // declares, which is what the home screen would show.
    public static XmlAttribute? LauncherAttribute(XmlNode manifest, AndroidAttr attr)
    {
        if (manifest.Children.FirstOrDefault(c => c.Name == "application") is not { } application)
            return null;

        return application.Attr(attr) ?? application.Children
            .Where(c => c.Name is "activity" or "activity-alias" && IsLauncher(c))
            .Select(c => c.Attr(attr))
            .FirstOrDefault(a => a is not null);
    }

    private static bool IsLauncher(XmlNode activity) =>
        activity.Children.Where(c => c.Name == "intent-filter")
            .SelectMany(f => f.Children)
            .Any(c => c.Name == "category" && c.Attr(AndroidAttr.NameAttribute)?.RawValue == LauncherCategory);
}
