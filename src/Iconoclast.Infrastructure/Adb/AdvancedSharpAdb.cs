using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;
using Iconoclast.Infrastructure.Android;

namespace Iconoclast.Infrastructure.Adb;

internal sealed class AdvancedSharpAdb : IAdb
{
    private readonly AdbClient _client = new();
    // Looked up again until found: adb may be downloaded while the app runs.
    private string? _foundAdbPath;
    private string? AdbPath => _foundAdbPath ??= AdbLocator.Locate();
    private readonly SemaphoreSlim _startGate = new(1, 1);
    private bool _serverReady;
    private Process? _recordProcess;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _withoutExecOut = new();

    public async Task<IReadOnlyList<AdbDevice>> ListDevicesAsync(CancellationToken ct = default)
    {
        await EnsureServerAsync(ct);
        var devices = await _client.GetDevicesAsync(ct);
        return devices
            .Select(d => new AdbDevice(d.Serial, d.State.ToString(), d.Model, d.Product, d.Name))
            .ToList();
    }

    public async Task<string> ShellAsync(string serial, string command, CancellationToken ct = default)
    {
        await EnsureServerAsync(ct);
        var device = new DeviceData { Serial = serial };

        if (Encoding.UTF8.GetByteCount(command) > Shell.MaxCommandBytes &&
            int.TryParse(await ShellAsync(serial, "getprop ro.build.version.sdk", ct), out var sdk) && sdk < 24)
            throw new AdbException("The command is too long for this phone's Android version.");

        // ExecuteRemoteEnumerable is synchronous and ignores the token, and a stalled USB link can
        // leave it waiting forever. WaitAsync lets a cancelled caller move on; the blocked worker is
        // abandoned and ends when adb drops the connection.
        return await Task.Run(
            () => string.Join('\n', _client.ExecuteRemoteEnumerable(command, device, Encoding.UTF8)),
            ct).WaitAsync(ct);
    }

    public async Task<byte[]> ExecOutAsync(string serial, string command, CancellationToken ct = default)
    {
        await EnsureServerAsync(ct);
        if (!_withoutExecOut.ContainsKey(serial))
        {
            var (output, error) = await RunForBytesAsync(ct, "-s", serial, "exec-out", command);
            if (output.Length > 0 || !error.Contains("closed", StringComparison.Ordinal))
                return output;
            _withoutExecOut.TryAdd(serial, true);
        }

        // Android 4 has no exec service, and its shell runs in a terminal that rewrites every \n (as
        // does adb on Windows). The echo shows what one \n turns into, so it can be turned back.
        var (mangled, _) = await RunForBytesAsync(ct, "-s", serial, "shell", $"echo; {command}");
        return RestoreNewlines(mangled);
    }

    internal static byte[] RestoreNewlines(byte[] mangled)
    {
        var first = Array.IndexOf(mangled, (byte)'\n');
        if (first < 0)
            return [];
        ReadOnlySpan<byte> newline = mangled.AsSpan(0, first + 1);
        var rest = mangled.AsSpan(first + 1);
        var result = new byte[rest.Length];
        var length = 0;
        foreach (var b in rest)
        {
            result[length++] = b;
            // The bytes before a \n are the terminal's only as many as it adds; more are the file's own.
            if (b == '\n' && result.AsSpan(0, length).EndsWith(newline))
            {
                length -= newline.Length;
                result[length++] = b;
            }
        }
        return result[..length];
    }

    private async Task<(byte[] Output, string Error)> RunForBytesAsync(CancellationToken ct, params string[] args)
    {
        if (AdbPath is null)
            throw new AdbNotFoundException();

        var psi = new ProcessStartInfo
        {
            FileName = AdbPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi) ?? throw new AdbException("Could not start adb exec-out.");

        // Read the raw byte stream directly; going through StandardOutput (a StreamReader) would
        // decode text and corrupt binary payloads.
        using var buffer = new MemoryStream();
        var copy = proc.StandardOutput.BaseStream.CopyToAsync(buffer, ct);
        var drainErr = proc.StandardError.ReadToEndAsync(ct);
        await copy;
        await proc.WaitForExitAsync(ct);
        return (buffer.ToArray(), await drainErr);
    }

    public Task PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default)
        => RunAdbAsync("pull", ct, "-s", serial, "pull", remotePath, localPath);

    public Task PullManyAsync(string serial, IReadOnlyList<string> remotePaths, string localDirectory, CancellationToken ct = default)
        => RunAdbAsync("pull", ct, ["-s", serial, "pull", .. remotePaths, localDirectory]);

    public Task PushAsync(string serial, string localPath, string remotePath, CancellationToken ct = default)
        => RunAdbAsync("push", ct, "-s", serial, "push", localPath, remotePath);

    public Task PushManyAsync(string serial, IReadOnlyList<string> localPaths, string remoteDirectory, CancellationToken ct = default)
        => RunAdbAsync("push", ct, ["-s", serial, "push", .. localPaths, remoteDirectory]);

    public async Task StartScreenRecordAsync(string serial, string remotePath, CancellationToken ct = default)
    {
        await EnsureServerAsync(ct);
        if (AdbPath is null)
            throw new AdbNotFoundException();

        var psi = new ProcessStartInfo
        {
            FileName = AdbPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-s", serial, "shell", "screenrecord", "--bit-rate", "8000000", remotePath })
            psi.ArgumentList.Add(arg);

        _recordProcess = Process.Start(psi) ?? throw new AdbException("Could not start screenrecord.");
    }

    public async Task StopScreenRecordAsync(string serial, CancellationToken ct = default)
    {
        // Signal screenrecord to stop and flush the file; pkill returns non-zero if nothing
        // matched, which ShellAsync does not treat as an error.
        try { await ShellAsync(serial, "pkill -INT screenrecord", ct); } catch { /* best effort */ }

        if (_recordProcess is { } proc)
        {
            try { await proc.WaitForExitAsync(ct); } catch { /* ignore */ }
            proc.Dispose();
            _recordProcess = null;
        }

        // Give the on-device muxer a moment to finalize the mp4 before it is pulled.
        await Task.Delay(600, ct);
    }

    // Streams `adb logcat` line by line until the caller stops enumerating (cancellation
    // kills the process). -T 200 bounds the initial backlog, then it runs live.
    public async IAsyncEnumerable<string> StreamLogcatAsync(string serial, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await EnsureServerAsync(ct);
        if (AdbPath is null)
            throw new AdbNotFoundException();

        var psi = new ProcessStartInfo
        {
            FileName = AdbPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-s", serial, "logcat", "-v", "threadtime", "-T", "200" })
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi) ?? throw new AdbException("Could not start logcat.");
        try
        {
            while (true)
            {
                string? line;
                try
                {
                    line = await proc.StandardOutput.ReadLineAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    yield break;
                }

                if (line is null)
                    yield break;

                yield return line;
            }
        }
        finally
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
        }
    }

    public Task<string> EnableTcpIpAsync(string serial, int port, CancellationToken ct = default)
        => RunAdbCaptureAsync(ct, "-s", serial, "tcpip", port.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public Task<string> ConnectAsync(string endpoint, CancellationToken ct = default)
        => RunAdbCaptureAsync(ct, "connect", endpoint);

    public Task<string> DisconnectAsync(string endpoint, CancellationToken ct = default)
        => RunAdbCaptureAsync(ct, "disconnect", endpoint);

    public Task<string> PairAsync(string endpoint, string code, CancellationToken ct = default)
        => RunAdbCaptureAsync(ct, "pair", endpoint, code);

    public Task<string> MdnsServicesAsync(CancellationToken ct = default)
        => RunAdbCaptureAsync(ct, "mdns", "services");

    // install prints its progress to stdout and the reason for a failure ("Failure [INSTALL_…]")
    // to stderr, so both are returned for the caller to judge.
    public async Task<string> InstallAsync(string serial, IReadOnlyList<string> localApks, string? installer = null, CancellationToken ct = default)
    {
        string[] installerArgs = installer is null ? [] : ["-i", installer];
        string[] args = ["-s", serial, localApks.Count > 1 ? "install-multiple" : "install", "-r", .. installerArgs, .. localApks];
        var (stdout, stderr, _) = await RunAdbProcessAsync(ct, args);
        return $"{stdout}\n{stderr}".Trim();
    }

    // Like RunAdbAsync but returns the command's output instead of throwing on a non-zero exit;
    // used for connect/tcpip, whose result must be read from the text (adb connect exits zero
    // even when it prints "failed to connect").
    private async Task<string> RunAdbCaptureAsync(CancellationToken ct, params string[] args)
    {
        var (stdout, stderr, _) = await RunAdbProcessAsync(ct, args);
        return (string.IsNullOrWhiteSpace(stdout) ? stderr : stdout).Trim();
    }

    private async Task RunAdbAsync(string verb, CancellationToken ct, params string[] args)
    {
        var (stdout, stderr, exitCode) = await RunAdbProcessAsync(ct, args);
        if (exitCode != 0)
        {
            var reason = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            throw new AdbException($"adb {verb} failed: {reason.Trim()}");
        }
    }

    // Runs the adb executable itself (not the client library) with each argument passed as-is:
    // ArgumentList quotes them, so a path with spaces or quotes stays one argument.
    private async Task<(string Stdout, string Stderr, int ExitCode)> RunAdbProcessAsync(CancellationToken ct, string[] args)
    {
        await EnsureServerAsync(ct);
        if (AdbPath is null)
            throw new AdbNotFoundException();

        var psi = new ProcessStartInfo
        {
            FileName = AdbPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi) ?? throw new AdbException($"Could not start adb for {args.FirstOrDefault()}.");
        // `adb connect` to an address nobody answers waits about 20 s; a caller that gives up
        // sooner must not leave that process behind.
        using var kill = ct.Register(() =>
        {
            try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* already exited */ }
        });
        // Both streams are drained at once: reading one to the end first can deadlock when adb
        // fills the other's pipe buffer.
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return (await stdoutTask, await stderrTask, proc.ExitCode);
    }

    private async Task EnsureServerAsync(CancellationToken ct)
    {
        if (_serverReady)
            return;

        await _startGate.WaitAsync(ct);
        try
        {
            if (_serverReady)
                return;

            if (AdbPath is null)
                throw new AdbNotFoundException();

            await Task.Run(() =>
            {
                try
                {
                    if (!AdbServer.Instance.GetStatus().IsRunning)
                        new AdbServer().StartServer(AdbPath, false);
                }
                catch (Exception ex) when (ex is not AdbNotFoundException)
                {
                    throw new AdbException("Failed to start the ADB server.", ex);
                }
            }, ct);

            _serverReady = true;
        }
        finally
        {
            _startGate.Release();
        }
    }
}
