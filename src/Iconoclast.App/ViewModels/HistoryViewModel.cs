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

    public ObservableCollection<ChangeRecord> Records { get; } = [];

    // Set by the owner: an undo changes the phone, so the app list and privacy review must reload.
    public Func<Task>? AfterUndo { get; set; }

    [ObservableProperty] private ChangeRecord? _selectedRecord;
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
        if (_serial is null || SelectedRecord is not { } record)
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
            await _manager.UndoAsync(record);
            await LoadAsync();
            Status = $"Undone: {record.PackageName}";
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
                Records.Add(record);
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
