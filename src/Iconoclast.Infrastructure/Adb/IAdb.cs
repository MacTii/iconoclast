namespace Iconoclast.Infrastructure.Adb;

// Wąski kontrakt na serwer ADB. Celowo ukrywa AdvancedSharpAdbClient, żeby reszta
// Infrastructure (parsowanie pm/dumpsys) nie zależała od konkretnej biblioteki
// i dała się testować na podstawionym IAdb.
internal interface IAdb
{
    Task<IReadOnlyList<AdbDevice>> ListDevicesAsync(CancellationToken ct = default);

    // Zwraca pełny tekst stdout polecenia shell (połączone linie).
    Task<string> ShellAsync(string serial, string command, CancellationToken ct = default);
}

internal sealed record AdbDevice(string Serial, string State, string? Model, string? Product, string? Name);
