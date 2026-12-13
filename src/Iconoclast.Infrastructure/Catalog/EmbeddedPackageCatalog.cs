using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;

namespace Iconoclast.Infrastructure.Catalog;

// Ziarno katalogu ryzyka: mała, ręcznie dobrana lista popularnego bloatware.
// Docelowo zastąpi/uzupełni ją import bazy UAD-ng (per producent) do SQLite.
internal sealed class EmbeddedPackageCatalog : IPackageCatalog
{
    private static readonly Dictionary<string, PackageInfo> Entries = Build();

    public bool TryGet(string packageName, out PackageInfo? info)
        => Entries.TryGetValue(packageName, out info);

    private static Dictionary<string, PackageInfo> Build()
    {
        var items = new[]
        {
            new PackageInfo("com.facebook.katana", RiskLevel.Recommended, "Aplikacja Facebook (często preinstalowana, działa w tle)."),
            new PackageInfo("com.facebook.appmanager", RiskLevel.Recommended, "Instalator/aktualizator usług Facebooka."),
            new PackageInfo("com.facebook.services", RiskLevel.Recommended, "Usługi Facebooka działające w tle."),
            new PackageInfo("com.facebook.system", RiskLevel.Recommended, "Systemowy komponent Facebooka."),
            new PackageInfo("com.google.android.apps.tachyon", RiskLevel.Advanced, "Google Meet/Duo — bezpiecznie usuwalny, jeśli nieużywany."),
            new PackageInfo("com.google.android.googlequicksearchbox", RiskLevel.Expert, "Asystent Google / wyszukiwanie — usunięcie wyłącza Asystenta."),
            new PackageInfo("com.android.chrome", RiskLevel.Advanced, "Przeglądarka Chrome — usuwalna, jeśli masz inną przeglądarkę."),
            new PackageInfo("com.netflix.partner.activation", RiskLevel.Recommended, "Aktywator partnerski Netflixa (bloatware)."),
            new PackageInfo("com.netflix.mediaclient", RiskLevel.Recommended, "Aplikacja Netflix (preinstalowana)."),
            new PackageInfo("com.microsoft.skydrive", RiskLevel.Recommended, "OneDrive (preinstalowany bloatware)."),
            new PackageInfo("com.microsoft.office.officehubrow", RiskLevel.Recommended, "Microsoft Office (preinstalowany)."),
            new PackageInfo("com.samsung.android.bixby.agent", RiskLevel.Advanced, "Bixby — asystent Samsunga."),
            new PackageInfo("com.samsung.android.app.spage", RiskLevel.Advanced, "Samsung Free / panel na ekranie głównym."),
            new PackageInfo("com.miui.analytics", RiskLevel.Recommended, "Telemetria/analityka Xiaomi (MIUI)."),
            new PackageInfo("com.miui.msa.global", RiskLevel.Recommended, "System reklam Xiaomi (MIUI System Ads)."),
            new PackageInfo("com.android.systemui", RiskLevel.Unsafe, "Interfejs systemowy — usunięcie uniemożliwi korzystanie z telefonu."),
            new PackageInfo("com.android.settings", RiskLevel.Unsafe, "Ustawienia systemu — nie usuwać."),
            new PackageInfo("com.android.phone", RiskLevel.Unsafe, "Obsługa telefonii/połączeń — nie usuwać."),
        };

        return items.ToDictionary(p => p.PackageName, StringComparer.Ordinal);
    }
}
