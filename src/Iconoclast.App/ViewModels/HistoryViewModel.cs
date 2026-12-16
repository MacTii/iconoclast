using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Changes;

namespace Iconoclast.App.ViewModels;

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private string? _serial;

    public HistoryViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<HistoryRow> Records { get; } = [];

    // Set by the owner: turns a package name into the app's label, when the app is on the phone.
    public Func<string, string?>? AppNameOf { get; set; }

    // Set by the owner: an undo changes the phone, so the app list and privacy review must reload.
    public Func<Task>? AfterUndo { get; set; }

    [ObservableProperty] private HistoryRow? _selectedRow;
    [ObservableProperty] private bool _isBusy;
    // What IsBusy is waiting for, shown over the view while it lasts.
    [ObservableProperty] private string _busyText = "";
    [ObservableProperty] private string _status = "No device.";

    public void SetDevice(string? serial)
    {
        _serial = serial;
        Records.Clear();
        if (serial is null)
        {
            Status = "No device.";
            return;
        }
        _ = LoadAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private async Task UndoSelectedAsync()
    {
        if (_serial is not { } serial || SelectedRow?.Record is not { } record)
            return;
        if (record.Reverted || !record.Succeeded)
        {
            Status = "This entry cannot be undone.";
            return;
        }
        if (!record.Action.IsReversible())
        {
            Status = record.Action == ChangeAction.Update
                ? "An update cannot be undone: Android does not allow going back to the older version."
                : "This kind of change cannot be undone.";
            return;
        }

        BusyText = "Undoing the change on the phone…";
        IsBusy = true;
        try
        {
            await _manager.UndoAsync(serial, record);
            await LoadAsync();
            Status = $"Undone: {NameOf(record)}.";
            if (AfterUndo is { } refresh)
                await refresh();
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Changes to apps are logged by package; contacts and files by what was added or deleted.
    private string NameOf(ChangeRecord record) => AppNameOf?.Invoke(record.PackageName) ?? record.PackageName;

    private async Task LoadAsync()
    {
        if (_serial is not { } serial)
            return;

        BusyText = "Reading the change history…";
        IsBusy = true;
        try
        {
            var records = await _manager.GetHistoryAsync(serial);
            Records.Clear();
            foreach (var record in records)
                Records.Add(new HistoryRow(record, NameOf(record)));
            Status = records.Count == 0 ? "No changes recorded yet." : records.Count == 1 ? "1 change" : $"{records.Count} changes";
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}

public sealed record HistoryRow(ChangeRecord Record, string Item)
{
    public string Succeeded => Record.Succeeded ? "Yes" : "No";
    public string Reverted => Record.Reverted ? "Yes" : "No";
}
