using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;

namespace Iconoclast.App.ViewModels;

// The Privacy tab: which apps can reach location, microphone, contacts, SMS and the rest, across
// the whole phone. Built from one permissions dump, joined with the Apps list for names and icons.
public sealed partial class PrivacyViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private List<PrivacyRowViewModel> _allRows = [];

    public PrivacyViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<PrivacyTileViewModel> Tiles { get; } = [];
    public ObservableCollection<PrivacyRowViewModel> Rows { get; } = [];

    [ObservableProperty] private PrivacyRowViewModel? _selectedRow;
    // Several tiles can be on at once; the list then shows apps that hold all of them, so each
    // extra tile narrows it further (e.g. apps that can both track location and use the microphone).
    private readonly HashSet<PrivacyCategory> _filter = [];
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _filterSummary = "";
    [ObservableProperty] private string _status = "Connect a phone to review which apps can reach your data.";

    // Set by the owner: revoking goes through the device queue and the change log.
    public Func<AppRowViewModel, AppPermission, Task>? PermissionToggler { get; set; }

    public async Task LoadAsync(string serial, IReadOnlyList<AppRowViewModel> apps)
    {
        IsLoading = true;
        Status = "Reading permissions…";
        try
        {
            var permissions = await _manager.GetAllPermissionsAsync(serial);
            var recent = await ReadRecentAccessAsync(serial);
            var selected = SelectedRow?.App.PackageName;

            // An app removed for the user, or with no APK, keeps its grants on record but cannot use them.
            _allRows = apps
                .Where(app => app.State is not (AppState.UninstalledForUser or AppState.ApkMissing))
                .Select(app => new PrivacyRowViewModel(app,
                    permissions.TryGetValue(app.PackageName, out var list) ? list : [],
                    recent.GetValueOrDefault(app.PackageName)))
                .Where(row => row.Access.Count > 0)
                .OrderByDescending(row => row.Categories.Count)
                .ThenBy(row => row.App.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            BuildTiles();
            ApplyFilter();
            SelectedRow = Rows.FirstOrDefault(r => r.App.PackageName == selected);
            var watching = _allRows.Count(r => r.UsedWithin(TimeSpan.FromDays(1),
                PrivacyCategory.Location, PrivacyCategory.Microphone, PrivacyCategory.Camera));
            Status = $"{_allRows.Count} apps can reach sensitive data or features"
                     + (recent.Count > 0 ? $"; {watching} used location, microphone or camera in the last 24 hours" : "")
                     + ". Pick one or more categories to narrow the list.";
        }
        catch (Exception ex)
        {
            Status = $"Could not read permissions: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    // Usage times are a bonus on top of the grants: a phone that will not share them still gets the review.
    private async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<PrivacyCategory, TimeSpan>>> ReadRecentAccessAsync(string serial)
    {
        try
        {
            return await _manager.GetRecentAccessAsync(serial);
        }
        catch (Exception)
        {
            return new Dictionary<string, IReadOnlyDictionary<PrivacyCategory, TimeSpan>>();
        }
    }

    public void Clear()
    {
        _allRows = [];
        Tiles.Clear();
        Rows.Clear();
        SelectedRow = null;
        _filter.Clear();
    }

    [RelayCommand]
    private void ToggleFilter(PrivacyCategory category)
    {
        if (!_filter.Remove(category))
            _filter.Add(category);
        foreach (var tile in Tiles)
            tile.IsActive = _filter.Contains(tile.Category);
        ApplyFilter();
    }

    [RelayCommand]
    private Task RevokeAsync(PrivacyAccessViewModel access) =>
        SelectedRow is { } row && PermissionToggler is { } toggle
            ? toggle(row.App, access.Permission)
            : Task.CompletedTask;

    private void BuildTiles()
    {
        Tiles.Clear();
        foreach (var category in Enum.GetValues<PrivacyCategory>())
        {
            var count = _allRows.Count(r => r.Categories.Contains(category));
            if (count > 0)
                Tiles.Add(new PrivacyTileViewModel(category, count) { IsActive = _filter.Contains(category) });
        }
        // A category no longer held by any app would only ever empty the list.
        _filter.RemoveWhere(f => Tiles.All(t => t.Category != f));
    }

    private void ApplyFilter()
    {
        Rows.Clear();
        foreach (var row in _allRows.Where(r => _filter.All(r.Categories.Contains)))
            Rows.Add(row);
        FilterSummary = _filter.Count < 2 ? ""
            : Rows.Count == 0 ? "No app holds all the selected categories."
            : $"{Rows.Count} apps hold {(_filter.Count == 2 ? "both" : $"all {_filter.Count}")} selected categories.";
    }
}

public sealed partial class PrivacyTileViewModel(PrivacyCategory category, int count) : ObservableObject
{
    public PrivacyCategory Category { get; } = category;
    public string Title { get; } = PrivacyCategories.Title(category);
    public int Count { get; } = count;

    [ObservableProperty] private bool _isActive;
}

// One app in the review, with only the sensitive permissions it actually holds.
public sealed class PrivacyRowViewModel
{
    // Uses older than this are history, not "recently".
    private static readonly TimeSpan RecentWindow = TimeSpan.FromDays(7);

    private readonly IReadOnlyDictionary<PrivacyCategory, TimeSpan> _lastUse;

    public PrivacyRowViewModel(AppRowViewModel app, IReadOnlyList<AppPermission> permissions,
        IReadOnlyDictionary<PrivacyCategory, TimeSpan>? lastUse = null)
    {
        App = app;
        _lastUse = lastUse ?? new Dictionary<PrivacyCategory, TimeSpan>();
        Access = permissions
            .Where(p => p.Granted && PrivacyCategories.Of(p.Name) is not null)
            .Select(p => new PrivacyAccessViewModel(p, PrivacyCategories.Of(p.Name)!.Value,
                _lastUse.TryGetValue(PrivacyCategories.Of(p.Name)!.Value, out var ago) ? ago : null))
            .OrderBy(a => a.Category)
            .ThenBy(a => a.Permission.ShortName, StringComparer.Ordinal)
            .ToList();
        Categories = Access.Select(a => a.Category).Distinct().ToList();
        CategoryTitles = Categories.Select(PrivacyCategories.Title).ToList();
        RecentUse = string.Join(" · ", Categories
            .Where(c => _lastUse.TryGetValue(c, out var ago) && ago <= RecentWindow)
            .OrderBy(c => _lastUse[c])
            .Select(c => $"{PrivacyCategories.Title(c)} {TimeAgo.Format(_lastUse[c])}"));
    }

    // Only categories the app still holds: an op recorded before a revoke is not a current risk.
    public bool UsedWithin(TimeSpan window, params PrivacyCategory[] categories) =>
        categories.Any(c => Categories.Contains(c) && _lastUse.TryGetValue(c, out var ago) && ago <= window);

    public string RecentUse { get; }
    public bool HasRecentUse => RecentUse.Length > 0;

    public AppRowViewModel App { get; }
    public IReadOnlyList<PrivacyAccessViewModel> Access { get; }
    public IReadOnlyList<PrivacyCategory> Categories { get; }
    public IReadOnlyList<string> CategoryTitles { get; }
}

public sealed class PrivacyAccessViewModel(AppPermission permission, PrivacyCategory category, TimeSpan? lastUsed = null)
{
    public AppPermission Permission { get; } = permission;
    public PrivacyCategory Category { get; } = category;
    public string CategoryTitle => PrivacyCategories.Title(Category);
    public string LastUsed => lastUsed is { } ago ? $"last used {TimeAgo.Format(ago)}"
        : PrivacyCategories.IsUseRecorded(category) ? "no use on record" : "";
    public bool HasLastUsed => LastUsed.Length > 0;

    // Special access is switched in the phone's Settings; pm revoke only handles runtime grants.
    public bool CanRevoke => Permission.IsRuntime;
}
