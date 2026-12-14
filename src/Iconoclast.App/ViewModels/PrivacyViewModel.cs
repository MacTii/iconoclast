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
    [ObservableProperty] private PrivacyCategory? _filter;
    [ObservableProperty] private bool _isLoading;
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
            var selected = SelectedRow?.App.PackageName;

            // An app removed for the user, or with no APK, keeps its grants on record but cannot use them.
            _allRows = apps
                .Where(app => app.State is not (AppState.UninstalledForUser or AppState.ApkMissing))
                .Select(app => new PrivacyRowViewModel(app,
                    permissions.TryGetValue(app.PackageName, out var list) ? list : []))
                .Where(row => row.Access.Count > 0)
                .OrderByDescending(row => row.Categories.Count)
                .ThenBy(row => row.App.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            BuildTiles();
            ApplyFilter();
            SelectedRow = Rows.FirstOrDefault(r => r.App.PackageName == selected);
            Status = $"{_allRows.Count} apps can reach sensitive data or features. Pick a category to narrow the list.";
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

    public void Clear()
    {
        _allRows = [];
        Tiles.Clear();
        Rows.Clear();
        SelectedRow = null;
        Filter = null;
    }

    [RelayCommand]
    private void ToggleFilter(PrivacyCategory category)
    {
        Filter = Filter == category ? null : category;
        foreach (var tile in Tiles)
            tile.IsActive = tile.Category == Filter;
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
                Tiles.Add(new PrivacyTileViewModel(category, count) { IsActive = category == Filter });
        }
        // A filter whose category no longer has any app would show an empty list.
        if (Filter is { } f && Tiles.All(t => t.Category != f))
            Filter = null;
    }

    private void ApplyFilter()
    {
        Rows.Clear();
        foreach (var row in _allRows.Where(r => Filter is not { } f || r.Categories.Contains(f)))
            Rows.Add(row);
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
    public PrivacyRowViewModel(AppRowViewModel app, IReadOnlyList<AppPermission> permissions)
    {
        App = app;
        Access = permissions
            .Where(p => p.Granted && PrivacyCategories.Of(p.Name) is not null)
            .Select(p => new PrivacyAccessViewModel(p, PrivacyCategories.Of(p.Name)!.Value))
            .OrderBy(a => a.Category)
            .ThenBy(a => a.Permission.ShortName, StringComparer.Ordinal)
            .ToList();
        Categories = Access.Select(a => a.Category).Distinct().ToList();
        CategoryTitles = Categories.Select(PrivacyCategories.Title).ToList();
    }

    public AppRowViewModel App { get; }
    public IReadOnlyList<PrivacyAccessViewModel> Access { get; }
    public IReadOnlyList<PrivacyCategory> Categories { get; }
    public IReadOnlyList<string> CategoryTitles { get; }
}

public sealed class PrivacyAccessViewModel(AppPermission permission, PrivacyCategory category)
{
    public AppPermission Permission { get; } = permission;
    public PrivacyCategory Category { get; } = category;
    public string CategoryTitle => PrivacyCategories.Title(Category);

    // Special access is switched in the phone's Settings; pm revoke only handles runtime grants.
    public bool CanRevoke => Permission.IsRuntime;
}
