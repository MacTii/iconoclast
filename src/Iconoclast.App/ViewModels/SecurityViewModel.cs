using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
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

    // Set by the owner: refreshes what shows the change log after a change made here.
    public Func<Task>? AfterChange { get; set; }

    [ObservableProperty] private bool _isFindingsMode = true;
    [ObservableProperty] private bool _isSpecialAccessMode;
    [ObservableProperty] private bool _isBootMode;
    [ObservableProperty] private string? _actionStatus;
    [ObservableProperty] private int _specialAccessCount;
    [ObservableProperty] private int _bootStartCount;

    public ObservableCollection<SpecialAccessGroupViewModel> SpecialAccess { get; } = [];
    public ObservableCollection<BootStartRowViewModel> BootStarters { get; } = [];

    private string? _serial;
    private IReadOnlyList<AppRowViewModel> _apps = [];

    public async Task ScanAsync(string serial, IReadOnlyList<AppRowViewModel> apps)
    {
        IsScanning = true;
        Status = "Scanning…";
        _serial = serial;
        _apps = apps;
        ActionStatus = null;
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

            try
            {
                await LoadAccessAndBootAsync(serial, apps);
            }
            catch (Exception ex)
            {
                // The findings above stand on their own; an older phone may lack a command these use.
                ActionStatus = $"Could not list special access and start-up apps: {ex.Message}";
            }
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
        SpecialAccess.Clear();
        BootStarters.Clear();
        HighCount = MediumCount = LowCount = SpecialAccessCount = BootStartCount = 0;
        _serial = null;
        ActionStatus = null;
        CanBlockBoot = true;
    }

    // Apps the user installed only: system apps hold these by design, can rarely do without them,
    // and number in the hundreds (a Samsung phone has close to 300 start-up receivers).
    private async Task LoadAccessAndBootAsync(string serial, IReadOnlyList<AppRowViewModel> apps)
    {
        var userApps = apps
            .Where(a => a.Type == AppType.User && a.State is AppState.Enabled or AppState.Disabled or AppState.Sleeping)
            .ToDictionary(a => a.PackageName, StringComparer.Ordinal);
        var grants = await _manager.GetSpecialAccessAsync(serial, userApps.Keys.ToList());
        var receivers = await _manager.GetBootReceiversAsync(serial);
        var permissions = await _manager.GetAllPermissionsAsync(serial);
        bool SetsAlarms(string package) =>
            permissions.GetValueOrDefault(package)?.Any(p => p.Name == ExactAlarmPermission) == true;
        // What Iconoclast switched off no longer shows on the phone, so the log supplies it, to be put back.
        var undoable = (await _manager.GetHistoryAsync(serial))
            .Where(r => r.Succeeded && !r.Reverted && userApps.ContainsKey(r.PackageName))
            .ToList();

        SpecialAccess.Clear();
        var turnedOff = undoable.Where(r => r.Action == ChangeAction.DenySpecialAccess).ToList();
        foreach (var kind in Enum.GetValues<SpecialAccessKind>())
        {
            var held = grants.Where(g => g.Kind == kind)
                .Select(g => new SpecialAccessRowViewModel(g, userApps[g.PackageName], null));
            var op = SpecialAccessKinds.AppOps.TryGetValue(kind, out var entry) ? entry.AppOp : null;
            var off = turnedOff
                .Where(r => op is not null && r.Target?.Split('=')[0] == op && !grants.Any(g => g.Kind == kind && g.PackageName == r.PackageName))
                .Select(r => new SpecialAccessRowViewModel(new SpecialAccessGrant(r.PackageName, kind), userApps[r.PackageName], r));
            var rows = held.OrderBy(r => r.App.DisplayName, StringComparer.CurrentCultureIgnoreCase).Concat(off).ToList();
            if (rows.Count > 0)
                SpecialAccess.Add(new SpecialAccessGroupViewModel(kind, rows));
        }
        SpecialAccessCount = grants.Count;

        BootStarters.Clear();
        foreach (var (package, components) in receivers
                     .Where(kv => userApps.ContainsKey(kv.Key))
                     .OrderBy(kv => userApps[kv.Key].DisplayName, StringComparer.CurrentCultureIgnoreCase))
            BootStarters.Add(new BootStartRowViewModel(userApps[package], components, null) { SetsAlarms = SetsAlarms(package) });
        foreach (var record in undoable.Where(r => r.Action == ChangeAction.BlockBootStart && !receivers.ContainsKey(r.PackageName)))
            BootStarters.Add(new BootStartRowViewModel(userApps[record.PackageName], [], record));
        BootStartCount = BootStarters.Count(b => !b.IsBlocked);
    }

    // Google Play lets only alarm clocks, calendars and reminder apps declare it.
    private const string ExactAlarmPermission = "android.permission.USE_EXACT_ALARM";

    [RelayCommand]
    private Task TurnOffAsync(SpecialAccessRowViewModel row) => ChangeAsync(async serial =>
    {
        var record = await _manager.DenySpecialAccessAsync(serial, row.App.ToModel(), row.Grant);
        return record.Succeeded
            ? $"Turned off {row.Title} for {row.App.DisplayName}. Undo it here or from History."
            : $"Could not turn off {row.Title} for {row.App.DisplayName}: {record.Detail}";
    });

    [RelayCommand]
    private Task BlockBootAsync(BootStartRowViewModel row) => ChangeAsync(async serial =>
    {
        try
        {
            var record = await _manager.BlockBootStartAsync(serial, row.App.ToModel(), row.Components);
            return record.Succeeded
                ? $"{row.App.DisplayName} will no longer start with the phone. Undo it here or from History."
                : $"Could not stop {row.App.DisplayName} starting with the phone: {record.Detail}";
        }
        catch (NotSupportedException ex)
        {
            // Holds for every app on this phone, so the buttons give way to the app's own settings.
            CanBlockBoot = false;
            return ex.Message;
        }
    });

    // False once the phone has refused: newer Android lets only the app itself switch its receivers.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CannotBlockBoot))]
    private bool _canBlockBoot = true;
    public bool CannotBlockBoot => !CanBlockBoot;

    [RelayCommand]
    private async Task OpenAppSettingsAsync(BootStartRowViewModel row)
    {
        if (_serial is not { } serial)
            return;
        try
        {
            await _manager.OpenAppSettingsAsync(serial, row.App.PackageName);
            ActionStatus = $"Opened {row.App.DisplayName}'s settings on the phone's screen: Battery › Restricted keeps it from running in the background.";
        }
        catch (Exception ex)
        {
            ActionStatus = ex.Message;
        }
    }

    [RelayCommand]
    private Task UndoAsync(IUndoableRow row) => ChangeAsync(async serial =>
    {
        if (row.Record is not { } record)
            return null;
        await _manager.UndoAsync(serial, record);
        return $"Put back: {row.App.DisplayName}.";
    });

    [RelayCommand]
    private async Task OpenSettingsAsync(SpecialAccessRowViewModel row)
    {
        if (_serial is not { } serial || SpecialAccessKinds.SettingsAction(row.Grant.Kind) is not { } action)
            return;
        try
        {
            await _manager.OpenSettingsAsync(serial, action);
            ActionStatus = $"Opened {row.Title} settings on the phone's screen.";
        }
        catch (Exception ex)
        {
            ActionStatus = ex.Message;
        }
    }

    private async Task ChangeAsync(Func<string, Task<string?>> change)
    {
        if (_serial is not { } serial)
            return;
        IsScanning = true;
        try
        {
            ActionStatus = await change(serial);
            await LoadAccessAndBootAsync(serial, _apps);
            if (AfterChange is not null)
                await AfterChange();
        }
        catch (Exception ex)
        {
            ActionStatus = $"Failed: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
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

// A row the log can put back: one Iconoclast switched off, shown until it is undone.
public interface IUndoableRow
{
    AppRowViewModel App { get; }
    ChangeRecord? Record { get; }
}

public sealed class SpecialAccessGroupViewModel(SpecialAccessKind kind, IReadOnlyList<SpecialAccessRowViewModel> rows)
{
    public string Title { get; } = SpecialAccessKinds.Title(kind);
    public string Explanation { get; } = SpecialAccessKinds.Explanation(kind);
    public IReadOnlyList<SpecialAccessRowViewModel> Rows { get; } = rows;
}

public sealed class SpecialAccessRowViewModel(SpecialAccessGrant grant, AppRowViewModel app, ChangeRecord? record) : IUndoableRow
{
    public SpecialAccessGrant Grant { get; } = grant;
    public AppRowViewModel App { get; } = app;
    public ChangeRecord? Record { get; } = record;
    public string Title => SpecialAccessKinds.Title(Grant.Kind);

    public bool IsTurnedOff => Record is not null;
    public bool CanTurnOff => !IsTurnedOff && SpecialAccessKinds.CanSwitchOff(Grant.Kind);
    public bool CanOpenSettings => !IsTurnedOff && SpecialAccessKinds.SettingsAction(Grant.Kind) is not null;

    public string Note => IsTurnedOff
        ? "Turned off by Iconoclast"
        : $"{Source} · {(Grant.LastUsed is { } ago ? $"last used {Ago(ago)}" : "no use on record")}";

    // "default" means the app holds it through its permission, which the phone's own software
    // grants to its preinstalled apps; an explicit allow is what the Settings switch writes.
    private string Source => Grant.AppOp is null || Grant.Mode == "allow"
        ? "Allowed in Settings"
        : "Granted with the phone's software";

    internal static string Ago(TimeSpan ago) => ago switch
    {
        { TotalMinutes: < 1 } => "just now",
        { TotalHours: < 1 } => $"{(int)ago.TotalMinutes} min ago",
        { TotalDays: < 1 } => $"{(int)ago.TotalHours} h ago",
        { TotalDays: < 2 } => "yesterday",
        _ => $"{(int)ago.TotalDays} days ago"
    };
}

public sealed class BootStartRowViewModel(AppRowViewModel app, IReadOnlyList<string> components, ChangeRecord? record) : IUndoableRow
{
    public AppRowViewModel App { get; } = app;
    public IReadOnlyList<string> Components { get; } = components;
    public ChangeRecord? Record { get; } = record;
    public bool IsBlocked => Record is not null;
    public bool CanBlock => !IsBlocked;
    public bool SetsAlarms { get; init; }
    public bool ShowAlarmWarning => SetsAlarms && !IsBlocked;

    public string Note => IsBlocked
        ? "Stopped from starting with the phone by Iconoclast"
        : Components.Count == 1 ? "1 start-up receiver" : $"{Components.Count} start-up receivers";
}
