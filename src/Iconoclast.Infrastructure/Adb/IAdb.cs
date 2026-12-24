namespace Iconoclast.Infrastructure.Adb;

// Narrow contract over the ADB server. Deliberately hides AdvancedSharpAdbClient so the
// rest of Infrastructure (pm/dumpsys parsing) does not depend on a specific library
// and can be tested against a substituted IAdb.
internal interface IAdb
{
    Task<IReadOnlyList<AdbDevice>> ListDevicesAsync(CancellationToken ct = default);

    Task<string> ShellAsync(string serial, string command, CancellationToken ct = default);

    // Runs a shell command via `adb exec-out` and returns its raw stdout bytes untouched
    // (no newline translation), for reading binary — e.g. byte ranges of an APK to extract an icon.
    Task<byte[]> ExecOutAsync(string serial, string command, CancellationToken ct = default);

    // File transfer runs the bundled adb executable directly (adb pull / adb push) rather than
    // the client's sync service, to avoid version-specific sync APIs.
    Task PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default);
    Task PushAsync(string serial, string localPath, string remotePath, CancellationToken ct = default);

    // One `adb pull` for several files into one local folder: per-file adb processes made
    // copying a camera roll crawl.
    Task PullManyAsync(string serial, IReadOnlyList<string> remotePaths, string localDirectory, CancellationToken ct = default);

    Task PushManyAsync(string serial, IReadOnlyList<string> localPaths, string remoteDirectory, CancellationToken ct = default);

    // adb install (one APK) or install-multiple (base + splits), replacing an installed version.
    // Returns adb's combined output: success is reported in text ("Success"), not the exit code.
    Task<string> InstallAsync(string serial, IReadOnlyList<string> localApks, string? installer = null, CancellationToken ct = default);

    // screenrecord runs until interrupted; Start spawns it, Stop signals it and waits for the
    // file to finalize. One recording per IAdb instance.
    Task StartScreenRecordAsync(string serial, string remotePath, CancellationToken ct = default);
    Task StopScreenRecordAsync(string serial, CancellationToken ct = default);

    // Live logcat; enumeration ends (and the process is killed) when the token is cancelled.
    IAsyncEnumerable<string> StreamLogcatAsync(string serial, CancellationToken ct = default);

    // Wireless-debugging host commands. Each returns adb's own stdout (or stderr when stdout is
    // empty) so the caller can read its status line — adb connect reports failure in text while
    // still exiting zero, so the text, not the exit code, is authoritative.
    Task<string> EnableTcpIpAsync(string serial, int port, CancellationToken ct = default);
    Task<string> ConnectAsync(string endpoint, CancellationToken ct = default);
    Task<string> DisconnectAsync(string endpoint, CancellationToken ct = default);
    Task<string> PairAsync(string endpoint, string code, CancellationToken ct = default);

    // `adb mdns services`: the wireless-debugging endpoints phones announce on the local network.
    Task<string> MdnsServicesAsync(CancellationToken ct = default);
}

internal sealed record AdbDevice(string Serial, string State, string? Model, string? Product, string? Name);
