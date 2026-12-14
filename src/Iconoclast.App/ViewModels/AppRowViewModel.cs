using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Iconoclast.Domain.Applications;

namespace Iconoclast.App.ViewModels;

public sealed partial class AppRowViewModel : ObservableObject
{
    public AppRowViewModel(InstalledApp app)
    {
        PackageName = app.PackageName;
        Label = app.Label;
        ApkPath = app.ApkPath;
        Type = app.Type;
        Risk = app.Risk;
        RiskDescription = app.RiskDescription;
        SizeBytes = app.SizeBytes;
        _state = app.State;
    }

    public string PackageName { get; }
    public string? Label { get; }
    public string? ApkPath { get; }
    public AppType Type { get; }
    public RiskLevel Risk { get; }
    public string? RiskDescription { get; }
    public long? SizeBytes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    private AppState _state;

    [ObservableProperty] private bool _isSelected;

    public string DisplayName => string.IsNullOrWhiteSpace(Label) ? PackageName : Label!;

    // Placeholder avatar until real APK icons are pulled from the device: a colored
    // monogram keyed on the package name, so each app keeps a stable color across runs.
    public string Initial
    {
        get
        {
            var name = DisplayName.TrimStart();
            return name.Length == 0 ? "?" : name[..1].ToUpperInvariant();
        }
    }

    public IBrush AvatarBrush => new SolidColorBrush(AvatarPalette[StableIndex(PackageName, AvatarPalette.Length)]);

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
