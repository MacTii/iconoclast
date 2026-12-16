using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Iconoclast.Domain.Applications;

namespace Iconoclast.App.ViewModels;

// Every package on the phone, the rows the Apps grid shows after filtering, and which are ticked.
public sealed partial class AppListViewModel : ObservableObject
{
    private readonly List<AppRowViewModel> _all = [];

    public IReadOnlyList<AppRowViewModel> All => _all;
    public ObservableCollection<AppRowViewModel> Rows { get; } = [];

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _showSystem = true;
    [ObservableProperty] private bool _showUser = true;
    [ObservableProperty] private bool _brandOnly;
    [ObservableProperty] private AppRowViewModel? _selectedApp;
    [ObservableProperty] private int _tickedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrandFilterText))]
    private string? _manufacturer;

    public string BrandFilterText => Manufacturer is { Length: > 0 } m ? $"{m} only" : "Brand only";

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnShowSystemChanged(bool value) => ApplyFilter();
    partial void OnShowUserChanged(bool value) => ApplyFilter();
    partial void OnBrandOnlyChanged(bool value) => ApplyFilter();

    partial void OnManufacturerChanged(string? value)
    {
        if (BrandOnly)
            ApplyFilter();
    }

    public void Load(IEnumerable<InstalledApp> apps)
    {
        foreach (var row in _all)
            row.PropertyChanged -= OnRowChanged;
        _all.Clear();
        foreach (var app in apps)
        {
            var row = new AppRowViewModel(app);
            row.PropertyChanged += OnRowChanged;
            _all.Add(row);
        }
        CountTicked();
        ApplyFilter();
    }

    public void Clear() => Load([]);

    public AppRowViewModel? Find(string packageName) => _all.FirstOrDefault(a => a.PackageName == packageName);

    public List<AppRowViewModel> Ticked() => _all.Where(a => a.IsSelected).ToList();

    // What an action applies to: every ticked row, or the highlighted row when none is ticked.
    public List<AppRowViewModel> Targets()
    {
        var targets = Ticked();
        if (targets.Count == 0 && SelectedApp is { } focused)
            targets = [focused];
        return targets;
    }

    public void Tick(Func<AppRowViewModel, bool> wanted)
    {
        foreach (var app in _all)
            app.IsSelected = wanted(app);
        CountTicked();
    }

    public void Reveal(string packageName)
    {
        SearchText = packageName;
        // The grid answers the rebuilt rows by clearing its selection, and that reaches this
        // binding after the rebuild; selecting once the grid has caught up makes it stick.
        Dispatcher.UIThread.Post(() => SelectedApp = Rows.FirstOrDefault(r => r.PackageName == packageName),
            DispatcherPriority.Background);
    }

    private void CountTicked() => TickedCount = _all.Count(a => a.IsSelected);

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppRowViewModel.IsSelected))
            CountTicked();
        // A name that arrives while a search is active may now match (or stop matching) it.
        // Names stream in for every app in the background, so touch only this row instead of
        // rebuilding the list each time.
        else if (e.PropertyName == nameof(AppRowViewModel.Label) && sender is AppRowViewModel row &&
                 !string.IsNullOrWhiteSpace(SearchText))
        {
            var shown = Rows.Contains(row);
            if (Matches(row) && !shown)
                ApplyFilter(); // a rebuild keeps the list in its loaded order
            else if (!Matches(row) && shown)
                Rows.Remove(row);
        }
    }

    private bool Matches(AppRowViewModel app)
    {
        if (!ShowSystem && app.Type == AppType.System)
            return false;
        if (!ShowUser && app.Type == AppType.User)
            return false;

        var term = SearchText.Trim();
        if (term.Length > 0 &&
            !app.PackageName.Contains(term, StringComparison.OrdinalIgnoreCase) &&
            !(app.Label?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
            return false;

        return !BrandOnly || BrandPrefixes(Manufacturer) is not { Length: > 0 } prefixes
               || prefixes.Any(p => app.PackageName.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    private void ApplyFilter()
    {
        // Rebuilding the collection clears the grid's selection; keep the highlighted app if it
        // is still listed, so the details panel does not blink away.
        var selected = SelectedApp;
        Rows.Clear();
        foreach (var app in _all.Where(Matches))
            Rows.Add(app);
        if (selected is not null && Rows.Contains(selected))
            SelectedApp = selected;
    }

    // Package-name prefixes used by each phone maker for its own preinstalled apps, so "Brand only"
    // can isolate the manufacturer's bloat. Unknown makers fall back to "com.<maker>.".
    private static string[] BrandPrefixes(string? manufacturer) => (manufacturer?.Trim().ToLowerInvariant()) switch
    {
        "lge" or "lg" => ["com.lge.", "com.lg."],
        "samsung" => ["com.samsung.", "com.sec."],
        "xiaomi" or "redmi" or "poco" => ["com.miui.", "com.xiaomi.", "com.mi."],
        "huawei" or "honor" => ["com.huawei.", "com.hihonor.", "com.honor."],
        "motorola" or "moto" => ["com.motorola.", "com.moto."],
        "oneplus" => ["com.oneplus.", "net.oneplus."],
        "oppo" => ["com.oppo.", "com.coloros."],
        "vivo" => ["com.vivo.", "com.bbk."],
        "realme" => ["com.realme.", "com.oppo."],
        "sony" => ["com.sonymobile.", "com.sony."],
        "asus" => ["com.asus."],
        "google" => ["com.google.android.apps."],
        null or "" => [],
        var m => [$"com.{m}."]
    };
}
