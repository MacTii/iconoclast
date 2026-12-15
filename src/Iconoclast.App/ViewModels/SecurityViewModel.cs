using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Security;

namespace Iconoclast.App.ViewModels;

// The Security tab. Scanning only reads; acting on a finding happens where the app is managed
// (Apps, Privacy), so every change still goes through the change log.
public sealed partial class SecurityViewModel : ObservableObject
{
    private readonly DeviceManager _manager;

    public SecurityViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<SecurityFindingViewModel> Findings { get; } = [];

    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _status =
        "Scan the phone for apps with the access malware relies on, and for settings that weaken it. "
        + "This is not an antivirus: it has no malware signatures.";
    [ObservableProperty] private int _highCount;
    [ObservableProperty] private int _mediumCount;
    [ObservableProperty] private int _lowCount;

    // Set by the owner: opens the app in the Apps tab.
    public Action<AppRowViewModel>? AppOpener { get; set; }

    public async Task ScanAsync(string serial, IReadOnlyList<AppRowViewModel> apps)
    {
        IsScanning = true;
        Status = "Scanning…";
        try
        {
            var byPackage = apps.ToDictionary(a => a.PackageName, StringComparer.Ordinal);
            var findings = await _manager.ScanSecurityAsync(serial, apps.Select(a => a.ToModel()));

            Findings.Clear();
            foreach (var finding in findings)
                Findings.Add(new SecurityFindingViewModel(finding,
                    finding.PackageName is { } p ? byPackage.GetValueOrDefault(p) : null));

            HighCount = findings.Count(f => f.Severity == FindingSeverity.High);
            MediumCount = findings.Count(f => f.Severity == FindingSeverity.Medium);
            LowCount = findings.Count(f => f.Severity == FindingSeverity.Low);
            Status = HighCount + MediumCount == 0
                ? "Nothing serious found. Low and info items are worth a glance."
                : "Review the items below, most serious first. Nothing was changed on the phone.";
        }
        catch (Exception ex)
        {
            Status = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    public void Clear()
    {
        Findings.Clear();
        HighCount = MediumCount = LowCount = 0;
    }

    [RelayCommand]
    private void OpenApp(SecurityFindingViewModel finding)
    {
        if (finding.App is { } app)
            AppOpener?.Invoke(app);
    }
}

public sealed class SecurityFindingViewModel(SecurityFinding finding, AppRowViewModel? app)
{
    public SecurityFinding Finding { get; } = finding;
    public AppRowViewModel? App { get; } = app;
    public bool HasApp => App is not null;

    // An app's own name says more than its package id; the id is still shown under it.
    // Only the first letter is lowered: titles carry proper names ("Google Play").
    public string Title => App is { } a ? $"{a.DisplayName}: {char.ToLowerInvariant(Finding.Title[0])}{Finding.Title[1..]}" : Finding.Title;
    public string SeverityText => Finding.Severity.ToString().ToUpperInvariant();
    public IBrush SeverityColor { get; } = new SolidColorBrush(Color.Parse(finding.Severity switch
    {
        FindingSeverity.High => "#EF5350",
        FindingSeverity.Medium => "#FFB74D",
        FindingSeverity.Low => "#64B5F6",
        _ => "#9E9E9E"
    }));
}
