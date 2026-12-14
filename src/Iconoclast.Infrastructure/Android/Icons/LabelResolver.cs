namespace Iconoclast.Infrastructure.Android.Icons;

// Resolves an app's launcher name (android:label) to text, preferring English because the UI is
// English regardless of the phone's own language.
internal static class LabelResolver
{
    private const int MaxDepth = 8;

    private static readonly ushort English = ResourceEntry.Locale('e', 'n');
    private static readonly ushort UnitedStates = ResourceEntry.Locale('U', 'S');

    // Android's pseudo-locales (en-XA accented, ar-XB and en-XC bidi) are test builds of the
    // strings that ship inside many APKs; showing one would print "[Ĝööĝļé …]" as the name.
    private static readonly HashSet<ushort> PseudoRegions =
    [
        ResourceEntry.Locale('X', 'A'),
        ResourceEntry.Locale('X', 'B'),
        ResourceEntry.Locale('X', 'C')
    ];

    public static string? Resolve(XmlNode manifest, IReadOnlyList<ApkSource> sources)
    {
        var attr = Manifest.LauncherAttribute(manifest, AndroidAttr.Label);
        if (attr?.RawValue is { Length: > 0 } literal)
            return Normalize(literal);
        return IconResolver.ReferenceId(attr) is { } id ? Normalize(ResolveString(id, sources, 0)) : null;
    }

    private static string? ResolveString(uint id, IReadOnlyList<ApkSource> sources, int depth)
    {
        if (depth > MaxDepth)
            return null;

        var best = sources
            .SelectMany(s => s.Table.Lookup(id).Select(entry => (s.Table, Entry: entry)))
            .Where(c => LocaleRank(c.Entry) >= 0)
            .OrderByDescending(c => LocaleRank(c.Entry))
            .FirstOrDefault();
        if (best.Table is null)
            return null;

        return best.Entry.Value.IsReference
            ? ResolveString(best.Entry.Value.Data, sources, depth + 1)
            : best.Table.GetString(best.Entry.Value);
    }

    // English (unqualified or US) first; then the app's default strings, which are English for
    // most apps; then other English variants; any other language only as a last resort.
    private static int LocaleRank(ResourceEntry entry)
    {
        if (PseudoRegions.Contains(entry.Country))
            return -1;
        if (entry.Language == English)
            return entry.Country == 0 || entry.Country == UnitedStates ? 3 : 1;
        return entry.Language == 0 ? 2 : 0;
    }

    // Some labels carry line breaks or padding meant for a launcher grid cell.
    private static string? Normalize(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return null;
        return string.Join(' ', label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
