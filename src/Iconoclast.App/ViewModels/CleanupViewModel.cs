using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.App.Converters;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Files;

namespace Iconoclast.App.ViewModels;

// "Free up space" in the Files tab: what fills shared storage and what could go. Deleting files is
// permanent and outside the change log, hence nothing is ticked by default and deletion takes a
// second click.
public sealed partial class CleanupViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private string? _serial;
    private bool _deletePending;

    public CleanupViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<CleanupItemViewModel> Items { get; } = [];
    public ObservableCollection<FolderBarViewModel> Folders { get; } = [];

    [ObservableProperty] private bool _isBusy;
    // What IsBusy is waiting for, shown over the view while it lasts.
    [ObservableProperty] private string _busyText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNothingToRemove))]
    private bool _hasScanned;

    public bool ShowNothingToRemove => HasScanned && Items.Count == 0;
    [ObservableProperty] private string _status = "Find what fills the phone's storage and what can go.";
    [ObservableProperty] private string _deleteText = "Delete selected";
    [ObservableProperty] private bool _canDelete;

    public void SetDevice(string? serial)
    {
        _serial = serial;
        Items.Clear();
        Folders.Clear();
        HasScanned = false;
        UpdateSelection();
    }

    [RelayCommand]
    public async Task ScanAsync()
    {
        if (_serial is not { } serial || IsBusy)
            return;

        BusyText = "Looking for files you can delete…";
        IsBusy = true;
        Status = "Measuring folders and looking for large files…";
        try
        {
            var report = await _manager.GetCleanupReportAsync(serial);

            Folders.Clear();
            var largest = Math.Max(1, report.Folders.Select(f => f.Bytes).DefaultIfEmpty(0).Max());
            foreach (var folder in report.Folders.Take(8))
                Folders.Add(new FolderBarViewModel(folder, 100.0 * folder.Bytes / largest));

            foreach (var item in Items)
                item.PropertyChanged -= Item_PropertyChanged;
            Items.Clear();
            foreach (var candidate in report.Candidates)
            {
                var item = new CleanupItemViewModel(candidate);
                item.PropertyChanged += Item_PropertyChanged;
                Items.Add(item);
            }

            HasScanned = true;
            var total = report.Candidates.Sum(c => c.Bytes);
            Status = report.Candidates.Count == 0
                ? "Nothing obvious to remove. The folder sizes show where the space goes."
                : $"{report.Candidates.Count} items could free up to {FileSizeConverter.Format(total)}. Tick what you no longer need; "
                  + "copy anything you want to keep to the PC first.";
        }
        catch (Exception ex)
        {
            Status = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            UpdateSelection();
        }
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        var selected = Items.Where(i => i.IsSelected).ToList();
        if (_serial is not { } serial || selected.Count == 0 || IsBusy)
            return;

        if (!_deletePending)
        {
            _deletePending = true;
            DeleteText = $"Click again to delete {selected.Count} permanently";
            return;
        }

        BusyText = "Deleting the selected files…";
        IsBusy = true;
        var freed = 0L;
        var failed = new List<string>();
        foreach (var item in selected)
        {
            try
            {
                await _manager.DeleteFileAsync(serial, item.Candidate.Path, item.Candidate.IsDirectory);
                freed += item.Candidate.Bytes;
                item.PropertyChanged -= Item_PropertyChanged;
                Items.Remove(item);
            }
            catch (Exception ex)
            {
                failed.Add($"{item.Candidate.Name}: {ex.Message}");
            }
        }
        IsBusy = false;
        UpdateSelection();
        Status = failed.Count == 0
            ? $"Freed {FileSizeConverter.Format(freed)}."
            : $"Freed {FileSizeConverter.Format(freed)}; could not delete {string.Join("; ", failed)}";
    }

    private void Item_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CleanupItemViewModel.IsSelected))
            UpdateSelection();
    }

    // Any change to the selection cancels a pending confirmation, so the second click always
    // confirms exactly the items the first one announced.
    private void UpdateSelection()
    {
        _deletePending = false;
        var selected = Items.Where(i => i.IsSelected).ToList();
        CanDelete = selected.Count > 0 && !IsBusy;
        DeleteText = selected.Count == 0
            ? "Delete selected"
            : $"Delete {selected.Count} ({FileSizeConverter.Format(selected.Sum(i => i.Candidate.Bytes))})";
    }
}

public sealed partial class CleanupItemViewModel(CleanupCandidate candidate) : ObservableObject
{
    public CleanupCandidate Candidate { get; } = candidate;

    [ObservableProperty] private bool _isSelected;

    public string Size => FileSizeConverter.Format(Candidate.Bytes);
    public string Folder => System.IO.Path.GetDirectoryName(Candidate.Path)?.Replace('\\', '/') ?? "";
    public string Modified => Candidate.Modified?.ToLocalTime().ToString("d") ?? "";

    public string Glyph => Candidate.Kind switch
    {
        CleanupKind.Installer => "📦",
        CleanupKind.ThumbnailCache => "🖼",
        _ => "📄"
    };

    public string Reason => Candidate.Kind switch
    {
        CleanupKind.Installer => Candidate.ApkInstalled switch
        {
            true => $"Installer for {Candidate.ApkPackage}, which is installed: the file only takes space.",
            false => $"Installer for {Candidate.ApkPackage}, which is not on this phone. Keep it only to install it again.",
            _ => "Installer file that could not be read; it may be incomplete or damaged."
        },
        CleanupKind.ThumbnailCache => "Gallery thumbnail cache: the phone rebuilds it when needed. Photos are not affected.",
        _ => "Large file. Copy it to the PC first if you want to keep it."
    };
}

public sealed class FolderBarViewModel(FolderUsage folder, double percent)
{
    public string Name { get; } = folder.Name;
    public string Size { get; } = FileSizeConverter.Format(folder.Bytes);
    public double Percent { get; } = percent;
}
