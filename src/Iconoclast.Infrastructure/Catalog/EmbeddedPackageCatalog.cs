using System.Text.Json;
using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;

namespace Iconoclast.Infrastructure.Catalog;

// Risk catalog backed by the Universal Android Debloater (UAD-ng) package database,
// embedded as Catalog/uad_lists.json (package -> { r: removal, d: description }).
// A short curated layer overrides a handful of common packages with friendlier wording.
internal sealed class EmbeddedPackageCatalog : IPackageCatalog
{
    private static readonly Dictionary<string, PackageInfo> Entries = Build();

    public bool TryGet(string packageName, out PackageInfo? info)
        => Entries.TryGetValue(packageName, out info);

    private static Dictionary<string, PackageInfo> Build()
    {
        var entries = LoadUadDatabase();

        // Curated overrides win over the imported data for these well-known packages.
        foreach (var o in CuratedOverrides())
            entries[o.PackageName] = o;

        return entries;
    }

    private static Dictionary<string, PackageInfo> LoadUadDatabase()
    {
        var result = new Dictionary<string, PackageInfo>(StringComparer.Ordinal);

        var assembly = typeof(EmbeddedPackageCatalog).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("uad_lists.json", StringComparison.Ordinal));
        if (name is null)
            return result;

        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
            return result;

        using var doc = JsonDocument.Parse(stream);
        foreach (var entry in doc.RootElement.EnumerateObject())
        {
            var risk = ParseRemoval(entry.Value.TryGetProperty("r", out var r) ? r.GetString() : null);
            var description = entry.Value.TryGetProperty("d", out var d) ? d.GetString() : null;
            result[entry.Name] = new PackageInfo(entry.Name, risk, string.IsNullOrWhiteSpace(description) ? null : description);
        }

        return result;
    }

    private static RiskLevel ParseRemoval(string? removal) => removal switch
    {
        "Recommended" => RiskLevel.Recommended,
        "Advanced" => RiskLevel.Advanced,
        "Expert" => RiskLevel.Expert,
        "Unsafe" => RiskLevel.Unsafe,
        _ => RiskLevel.Unknown
    };

    private static PackageInfo[] CuratedOverrides() =>
    [
        new("com.facebook.katana", RiskLevel.Recommended, "Facebook app (often preinstalled, runs in the background)."),
        new("com.facebook.appmanager", RiskLevel.Recommended, "Installer/updater for Facebook services."),
        new("com.facebook.services", RiskLevel.Recommended, "Facebook background services."),
        new("com.facebook.system", RiskLevel.Recommended, "Facebook system component."),
        new("com.google.android.apps.tachyon", RiskLevel.Advanced, "Google Meet/Duo — safe to remove if unused."),
        new("com.google.android.googlequicksearchbox", RiskLevel.Expert, "Google Assistant / search — removing it disables the Assistant."),
        new("com.android.chrome", RiskLevel.Advanced, "Chrome browser — removable if you have another browser."),
        new("com.netflix.partner.activation", RiskLevel.Recommended, "Netflix partner activation (bloatware)."),
        new("com.netflix.mediaclient", RiskLevel.Recommended, "Netflix app (preinstalled)."),
        new("com.microsoft.skydrive", RiskLevel.Recommended, "OneDrive (preinstalled bloatware)."),
        new("com.microsoft.office.officehubrow", RiskLevel.Recommended, "Microsoft Office (preinstalled)."),
        new("com.samsung.android.bixby.agent", RiskLevel.Advanced, "Bixby — Samsung's assistant."),
        new("com.samsung.android.app.spage", RiskLevel.Advanced, "Samsung Free / home-screen panel."),
        new("com.miui.analytics", RiskLevel.Recommended, "Xiaomi (MIUI) telemetry/analytics."),
        new("com.miui.msa.global", RiskLevel.Recommended, "Xiaomi ad system (MIUI System Ads)."),
        new("com.android.systemui", RiskLevel.Unsafe, "System interface — removing it makes the phone unusable."),
        new("com.android.settings", RiskLevel.Unsafe, "System settings — do not remove."),
        new("com.android.phone", RiskLevel.Unsafe, "Telephony/calls handling — do not remove."),
    ];
}
