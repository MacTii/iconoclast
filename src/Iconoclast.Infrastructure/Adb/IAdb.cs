namespace Iconoclast.Infrastructure.Adb;

// Narrow contract over the ADB server. Deliberately hides AdvancedSharpAdbClient so the
// rest of Infrastructure (pm/dumpsys parsing) does not depend on a specific library
// and can be tested against a substituted IAdb.
internal interface IAdb
{
    Task<IReadOnlyList<AdbDevice>> ListDevicesAsync(CancellationToken ct = default);

    // Returns the full stdout text of the shell command (joined lines).
    Task<string> ShellAsync(string serial, string command, CancellationToken ct = default);
}

internal sealed record AdbDevice(string Serial, string State, string? Model, string? Product, string? Name);
