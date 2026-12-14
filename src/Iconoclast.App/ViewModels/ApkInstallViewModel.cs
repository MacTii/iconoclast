using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;

namespace Iconoclast.App.ViewModels;

// An install waiting for the user's go-ahead: files dropped or picked are checked and described
// first, and only Confirm sends them to the phone.
public sealed partial class ApkInstallViewModel : ObservableObject
{
    private readonly DeviceManager _manager;

    public ApkInstallViewModel(DeviceManager manager) => _manager = manager;

    [ObservableProperty] private bool _isPending;
    [ObservableProperty] private string _summary = "";

    public ApkInfo? Apk { get; private set; }

    // Base APK first, then its splits: install-multiple wants them as one set.
    public IReadOnlyList<string> Files { get; private set; } = [];
    public AppRowViewModel? Existing { get; private set; }

    // Set by the owner, which runs the install through the device queue and the change log.
    public Func<ApkInstallViewModel, Task>? Installer { get; set; }

    // Returns why the paths cannot be installed, or null when an install is now pending.
    // A folder stands for the APKs directly inside it, which is how Back up APK… saves an app.
    public string? Prepare(IEnumerable<string> paths, Func<string, AppRowViewModel?> findInstalled)
    {
        Cancel();

        var files = paths
            .SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p, "*.apk") : [p])
            .Where(p => p.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count == 0)
            return "Drop an .apk file, or a folder saved by Back up APK…";

        var inspected = new List<(string Path, ApkInfo Info)>();
        foreach (var file in files)
        {
            if (_manager.InspectApk(file) is not { } info)
                return $"{Path.GetFileName(file)} is not an APK that can be read.";
            inspected.Add((file, info));
        }

        var packages = inspected.Select(i => i.Info.PackageName).Distinct().ToList();
        if (packages.Count > 1)
            return $"These files belong to different apps ({string.Join(", ", packages)}). Install one app at a time.";

        var bases = inspected.Where(i => !i.Info.IsSplit).ToList();
        if (bases.Count != 1)
            return bases.Count == 0
                ? "Only split APKs were given; the app's base APK is needed with them."
                : "More than one base APK was given for the same app; pick one version.";

        Apk = bases[0].Info;
        Files = [bases[0].Path, .. inspected.Where(i => i.Info.IsSplit).Select(i => i.Path)];
        Existing = findInstalled(Apk.PackageName);
        Summary = Describe(Apk, Existing, Files.Count - 1);
        IsPending = true;
        return null;
    }

    private static string Describe(ApkInfo apk, AppRowViewModel? existing, int splits)
    {
        var name = apk.Label ?? existing?.DisplayName ?? apk.PackageName;
        var parts = splits > 0 ? $" (base + {splits} split{(splits == 1 ? "" : "s")})" : "";
        return existing is null
            ? $"Install {name}{(apk.VersionName is { } v ? $" {v}" : "")}{parts} — {apk.PackageName}. " +
              "A new app: undo from History uninstalls it."
            : $"Replace {name} with{(apk.VersionName is { } w ? $" version {w}" : " this APK")}{parts} — {apk.PackageName}. " +
              "It keeps its data; this cannot be undone.";
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (!IsPending || Installer is not { } install)
            return;
        IsPending = false;
        await install(this);
    }

    [RelayCommand]
    private void Cancel()
    {
        IsPending = false;
        Apk = null;
        Files = [];
        Existing = null;
        Summary = "";
    }
}
