using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;

namespace Iconoclast.Infrastructure.Catalog;

// Seed risk catalog: a small, hand-picked list of common bloatware.
// Eventually replaced/augmented by importing the UAD-ng database (per manufacturer) into SQLite.
internal sealed class EmbeddedPackageCatalog : IPackageCatalog
{
    private static readonly Dictionary<string, PackageInfo> Entries = Build();

    public bool TryGet(string packageName, out PackageInfo? info)
        => Entries.TryGetValue(packageName, out info);

    private static Dictionary<string, PackageInfo> Build()
    {
        var items = new[]
        {
            new PackageInfo("com.facebook.katana", RiskLevel.Recommended, "Facebook app (often preinstalled, runs in the background)."),
            new PackageInfo("com.facebook.appmanager", RiskLevel.Recommended, "Installer/updater for Facebook services."),
            new PackageInfo("com.facebook.services", RiskLevel.Recommended, "Facebook background services."),
            new PackageInfo("com.facebook.system", RiskLevel.Recommended, "Facebook system component."),
            new PackageInfo("com.google.android.apps.tachyon", RiskLevel.Advanced, "Google Meet/Duo — safe to remove if unused."),
            new PackageInfo("com.google.android.googlequicksearchbox", RiskLevel.Expert, "Google Assistant / search — removing it disables the Assistant."),
            new PackageInfo("com.android.chrome", RiskLevel.Advanced, "Chrome browser — removable if you have another browser."),
            new PackageInfo("com.netflix.partner.activation", RiskLevel.Recommended, "Netflix partner activation (bloatware)."),
            new PackageInfo("com.netflix.mediaclient", RiskLevel.Recommended, "Netflix app (preinstalled)."),
            new PackageInfo("com.microsoft.skydrive", RiskLevel.Recommended, "OneDrive (preinstalled bloatware)."),
            new PackageInfo("com.microsoft.office.officehubrow", RiskLevel.Recommended, "Microsoft Office (preinstalled)."),
            new PackageInfo("com.samsung.android.bixby.agent", RiskLevel.Advanced, "Bixby — Samsung's assistant."),
            new PackageInfo("com.samsung.android.app.spage", RiskLevel.Advanced, "Samsung Free / home-screen panel."),
            new PackageInfo("com.miui.analytics", RiskLevel.Recommended, "Xiaomi (MIUI) telemetry/analytics."),
            new PackageInfo("com.miui.msa.global", RiskLevel.Recommended, "Xiaomi ad system (MIUI System Ads)."),
            new PackageInfo("com.android.systemui", RiskLevel.Unsafe, "System interface — removing it makes the phone unusable."),
            new PackageInfo("com.android.settings", RiskLevel.Unsafe, "System settings — do not remove."),
            new PackageInfo("com.android.phone", RiskLevel.Unsafe, "Telephony/calls handling — do not remove."),
        };

        return items.ToDictionary(p => p.PackageName, StringComparer.Ordinal);
    }
}
