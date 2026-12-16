using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Iconoclast.Domain.Applications;

namespace Iconoclast.App.ViewModels;

public sealed partial class AppRowViewModel : ObservableObject
{
    public AppRowViewModel(InstalledApp app)
    {
        PackageName = app.PackageName;
        _label = app.Label;
        ApkPath = app.ApkPath;
        Type = app.Type;
        Risk = app.Risk;
        RiskDescription = app.RiskDescription;
        SizeBytes = app.SizeBytes;
        DataBytes = app.DataBytes;
        CacheBytes = app.CacheBytes;
        _state = app.State;
    }

    public string PackageName { get; }
    public string? ApkPath { get; }
    public AppType Type { get; }
    public RiskLevel Risk { get; }
    public string? RiskDescription { get; }
    public long? SizeBytes { get; }
    public long? DataBytes { get; }
    public long? CacheBytes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    private AppState _state;

    [ObservableProperty] private bool _isSelected;

    // The launcher name read from the APK; arrives after the list is shown, so it is observable.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(Initial))]
    private string? _label;

    // The launcher icon read from the APK, shown over the monogram once it loads. Null while
    // loading, or when the app declares no icon of its own.
    [ObservableProperty] private Bitmap? _icon;

    // Guards against re-fetching: the row is realized repeatedly as the grid virtualizes.
    public bool AppearanceRequested { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(Label) ? PackageName : Label!;

    // Placeholder shown until (or unless) the real APK icon loads: a colored monogram
    // keyed on the package name, so each app keeps a stable color across runs.
    public string Initial
    {
        get
        {
            var name = DisplayName.TrimStart();
            return name.Length == 0 ? "?" : name[..1].ToUpperInvariant();
        }
    }

    public IBrush AvatarBrush => AvatarBrushFor(PackageName);

    public static IBrush AvatarBrushFor(string key) => new SolidColorBrush(AvatarPalette[StableIndex(key, AvatarPalette.Length)]);

    private static readonly Color[] AvatarPalette =
    [
        Color.Parse("#EF5350"), Color.Parse("#AB47BC"), Color.Parse("#5C6BC0"),
        Color.Parse("#29B6F6"), Color.Parse("#26A69A"), Color.Parse("#66BB6A"),
        Color.Parse("#FFA726"), Color.Parse("#8D6E63"), Color.Parse("#EC407A"),
        Color.Parse("#78909C")
    ];

    private static int StableIndex(string text, int modulo)
    {
        unchecked
        {
            var hash = 17;
            foreach (var c in text)
                hash = hash * 31 + c;
            return (hash & 0x7fffffff) % modulo;
        }
    }

    public string TypeText => Type == AppType.System ? "System" : "User";

    public string RiskText => Risk switch
    {
        RiskLevel.Recommended => "Safe to remove",
        RiskLevel.Advanced => "Advanced",
        RiskLevel.Expert => "Experts only",
        RiskLevel.Unsafe => "Do not remove",
        _ => "Unknown"
    };

    public string StateText => State switch
    {
        AppState.Enabled => "Enabled",
        AppState.Disabled => "Disabled",
        AppState.UninstalledForUser => "Uninstalled (restorable)",
        AppState.ApkMissing => "APK missing",
        AppState.Sleeping => "Sleeping",
        _ => "—"
    };

    public InstalledApp ToModel() => new()
    {
        PackageName = PackageName,
        Label = Label,
        ApkPath = ApkPath,
        Type = Type,
        State = State,
        Risk = Risk,
        RiskDescription = RiskDescription
    };
}
