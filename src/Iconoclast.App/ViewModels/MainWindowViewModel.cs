using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Iconoclast.Domain.Devices;

namespace Iconoclast.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private readonly List<AppRowViewModel> _allApps = [];

    // Serializuje operacje na urządzeniu: wybór urządzenia ładuje aplikacje w trakcie
    // RefreshDevices, więc zamiast gubić nakładające się wywołania ustawiamy je w kolejce.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public MainWindowViewModel(DeviceManager manager)
    {
        _manager = manager;
        _statusMessage = "Podłącz telefon z włączonym debugowaniem USB i kliknij „Odśwież”.";
        _ = RefreshDevicesCommand.ExecuteAsync(null);
    }

    public ObservableCollection<Device> Devices { get; } = [];
    public ObservableCollection<AppRowViewModel> Apps { get; } = [];

    [ObservableProperty] private Device? _selectedDevice;
    [ObservableProperty] private AppRowViewModel? _selectedApp;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _showSystem = true;
    [ObservableProperty] private bool _showUser = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage;
    [ObservableProperty] private string _batterySummary = "—";
    [ObservableProperty] private string _storageSummary = "—";

    partial void OnSelectedDeviceChanged(Device? value) => _ = LoadSelectedDeviceAsync();
    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnShowSystemChanged(bool value) => ApplyFilter();
    partial void OnShowUserChanged(bool value) => ApplyFilter();

    [RelayCommand]
    private Task RefreshDevicesAsync() => RunAsync(async () =>
    {
        var devices = await _manager.GetDevicesAsync();
        Devices.Clear();
        foreach (var d in devices)
            Devices.Add(d);

        // Ustawienie SelectedDevice wyzwala LoadSelectedDeviceAsync, które dołączy do kolejki.
        SelectedDevice = Devices.FirstOrDefault(d => d.State == DeviceConnectionState.Online)
                         ?? Devices.FirstOrDefault();

        StatusMessage = Devices.Count switch
        {
            0 => "Nie wykryto urządzeń. Sprawdź kabel i zgodę na debugowanie USB.",
            1 => $"Wykryto urządzenie: {Devices[0].DisplayName}.",
            _ => $"Wykryto {Devices.Count} urządzeń."
        };
    });

    [RelayCommand]
    private Task RefreshDiagnosticsAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is { } device)
            await LoadDiagnosticsCoreAsync(device.Serial);
    });

    [RelayCommand]
    private Task TrimCachesAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
            return;
        await _manager.TrimCachesAsync(device.Serial);
        StatusMessage = "Globalny cache został przycięty.";
    });

    [RelayCommand]
    private Task UninstallAsync() => ApplyToSelectedAsync(ChangeAction.UninstallForUser, "Odinstalowanie");

    [RelayCommand]
    private Task ReinstallAsync() => ApplyToSelectedAsync(ChangeAction.Reinstall, "Przywrócenie");

    [RelayCommand]
    private Task DisableAsync() => ApplyToSelectedAsync(ChangeAction.Disable, "Wyłączenie");

    [RelayCommand]
    private Task EnableAsync() => ApplyToSelectedAsync(ChangeAction.Enable, "Włączenie");

    [RelayCommand]
    private Task UndoLastAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
            return;

        var history = await _manager.GetHistoryAsync(device.Serial);
        var last = history.FirstOrDefault(r => r.Succeeded && !r.Reverted && IsReversible(r.Action));
        if (last is null)
        {
            StatusMessage = "Brak zmian do cofnięcia.";
            return;
        }

        await _manager.UndoAsync(last);
        await LoadAppsCoreAsync(device.Serial);
        StatusMessage = $"Cofnięto: {last.PackageName}.";
    });

    private Task ApplyToSelectedAsync(ChangeAction action, string verb) => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
        {
            StatusMessage = "Najpierw wybierz urządzenie.";
            return;
        }
        if (SelectedApp is not { } row)
        {
            StatusMessage = "Najpierw wybierz aplikację z listy.";
            return;
        }

        var record = await _manager.ApplyAsync(device.Serial, row.ToModel(), action);
        if (record.Succeeded)
        {
            row.State = StateAfter(action);
            StatusMessage = $"{verb}: {row.PackageName} — OK.";
        }
        else
        {
            StatusMessage = $"{verb}: {row.PackageName} — błąd: {record.Detail}";
        }
    });

    private Task LoadSelectedDeviceAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
        {
            _allApps.Clear();
            Apps.Clear();
            BatterySummary = "—";
            StorageSummary = "—";
            return;
        }

        await LoadAppsCoreAsync(device.Serial);
        await LoadDiagnosticsCoreAsync(device.Serial);
    });

    // *Core — bez semafora; wywoływane wyłącznie spod RunAsync, które już trzyma kolejkę.
    private async Task LoadAppsCoreAsync(string serial)
    {
        var apps = await _manager.GetAppsAsync(serial);
        _allApps.Clear();
        _allApps.AddRange(apps.Select(a => new AppRowViewModel(a)));
        ApplyFilter();
        StatusMessage = $"Załadowano {_allApps.Count} pakietów.";
    }

    private async Task LoadDiagnosticsCoreAsync(string serial)
    {
        var battery = await _manager.GetBatteryAsync(serial);
        var storage = await _manager.GetStorageAsync(serial);

        var temp = battery.TemperatureCelsius is { } c ? $", {c:0.0} °C" : string.Empty;
        BatterySummary = battery.LevelPercent is { } level
            ? $"{level}%{temp} ({battery.Status ?? "—"}, stan: {battery.Health ?? "—"})"
            : "brak danych";

        StorageSummary = storage is { TotalBytes: { } total, FreeBytes: { } free }
            ? $"{Gib(free)} wolne z {Gib(total)}"
            : "brak danych";
    }

    private void ApplyFilter()
    {
        IEnumerable<AppRowViewModel> query = _allApps;

        if (!ShowSystem)
            query = query.Where(a => a.Type != AppType.System);
        if (!ShowUser)
            query = query.Where(a => a.Type != AppType.User);

        var term = SearchText?.Trim();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(a => a.PackageName.Contains(term, StringComparison.OrdinalIgnoreCase));

        Apps.Clear();
        foreach (var app in query)
            Apps.Add(app);
    }

    private async Task RunAsync(Func<Task> body)
    {
        await _gate.WaitAsync();
        IsBusy = true;
        try
        {
            await body();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Błąd: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
        }
    }

    private static AppState StateAfter(ChangeAction action) => action switch
    {
        ChangeAction.UninstallForUser => AppState.UninstalledForUser,
        ChangeAction.Reinstall => AppState.Enabled,
        ChangeAction.Disable => AppState.Disabled,
        ChangeAction.Enable => AppState.Enabled,
        _ => AppState.Unknown
    };

    private static bool IsReversible(ChangeAction action) => action is
        ChangeAction.UninstallForUser or ChangeAction.Reinstall or ChangeAction.Disable or ChangeAction.Enable;

    private static string Gib(long bytes) => $"{bytes / 1024d / 1024d / 1024d:0.0} GiB";
}
