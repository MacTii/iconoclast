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
        _state = app.State;
    }

    public string PackageName { get; }
    public string? Label { get; }
    public string? ApkPath { get; }
    public AppType Type { get; }
    public RiskLevel Risk { get; }
    public string? RiskDescription { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    private AppState _state;

    public string DisplayName => string.IsNullOrWhiteSpace(Label) ? PackageName : Label!;

    public string TypeText => Type == AppType.System ? "Systemowa" : "Użytkownika";

    public string RiskText => Risk switch
    {
        RiskLevel.Recommended => "Można usunąć",
        RiskLevel.Advanced => "Zaawansowane",
        RiskLevel.Expert => "Tylko dla ekspertów",
        RiskLevel.Unsafe => "Nie usuwać",
        _ => "Nieznane"
    };

    public string StateText => State switch
    {
        AppState.Enabled => "Włączona",
        AppState.Disabled => "Wyłączona",
        AppState.UninstalledForUser => "Odinstalowana (do przywrócenia)",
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
