using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Iconoclast.Application.Ios;
using Iconoclast.Domain.Ios;

namespace Iconoclast.Infrastructure.Ios;

// Talks to iPhones by running ios_bridge.py with a Python that has pymobiledevice3. Iconoclast
// keeps that Python in a virtual environment of its own, so nothing is installed into the
// user's Python and removing the folder removes it all.
internal sealed class PyMobileDeviceService : IIosDeviceService
{
    // Pinned: the bridge relies on its API, which changes between major versions.
    internal const string LibraryVersion = "11.77.5";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _root;

    public PyMobileDeviceService(string? root = null) =>
        _root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Iconoclast", "ios");

    private string VenvPython => Path.Combine(_root, "venv", "Scripts", "python.exe");
    private string LibraryFolder => Path.Combine(_root, "venv", "Lib", "site-packages", "pymobiledevice3");
    private string BridgePath => Path.Combine(_root, "ios_bridge.py");

    public IosSupportState SupportState =>
        File.Exists(VenvPython) && Directory.Exists(LibraryFolder) ? IosSupportState.Ready
        : FindSystemPython() is not null ? IosSupportState.NeedsSetup
        : IosSupportState.NoPython;

    public async Task SetUpAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var python = FindSystemPython()
            ?? throw new IosException(IosErrorKind.Failed, "Python 3.9 or newer is needed. Install it from python.org, then try again.");

        Directory.CreateDirectory(_root);
        if (!File.Exists(VenvPython))
        {
            progress?.Report("Creating a Python environment for Iconoclast…");
            await RunCheckedAsync(python, ["-m", "venv", Path.Combine(_root, "venv")], TimeSpan.FromMinutes(3), ct);
        }

        progress?.Report($"Downloading pymobiledevice3 {LibraryVersion} and its parts, about 300 MB…");
        await RunCheckedAsync(VenvPython,
            ["-m", "pip", "install", "--disable-pip-version-check", "--no-input", $"pymobiledevice3=={LibraryVersion}"],
            TimeSpan.FromMinutes(15), ct);
        progress?.Report("iPhone support is ready.");
    }

    public async Task<IReadOnlyList<IosDevice>> GetDevicesAsync(CancellationToken ct = default)
    {
        var node = await RunBridgeAsync(["devices"], TimeSpan.FromSeconds(30), ct);
        return node.Deserialize<List<DeviceDto>>(Json)!
            .Select(d => new IosDevice(d.Udid, d.Name, d.ProductType, d.Version, d.Connection ?? "USB", d.Paired))
            .ToList();
    }

    public async Task<IosOverview> GetOverviewAsync(string udid, CancellationToken ct = default)
    {
        var dto = (await RunBridgeAsync(["overview", udid], TimeSpan.FromSeconds(60), ct)).Deserialize<OverviewDto>(Json)!;
        return new IosOverview(dto.Name, dto.ProductType, dto.Version, dto.Build,
            dto.Storage ?? new IosStorage(null, null, null), dto.Battery ?? new IosBattery());
    }

    public async Task<IReadOnlyList<IosApp>> GetAppsAsync(string udid, CancellationToken ct = default)
    {
        // Sizes are worked out on the phone, which takes a while with a hundred apps.
        var node = await RunBridgeAsync(["apps", udid], TimeSpan.FromMinutes(3), ct);
        return node.Deserialize<List<IosApp>>(Json)!;
    }

    public async Task<IReadOnlyList<string>> GetCrashReportNamesAsync(string udid, CancellationToken ct = default)
    {
        var node = await RunBridgeAsync(["crashes", udid], TimeSpan.FromSeconds(60), ct);
        return node.Deserialize<List<string>>(Json)!;
    }

    private async Task<JsonNode> RunBridgeAsync(string[] args, TimeSpan timeout, CancellationToken ct)
    {
        if (SupportState != IosSupportState.Ready)
            throw new IosException(IosErrorKind.Failed, "iPhone support is not set up yet.");
        WriteBridge();

        var (stdout, stderr, _) = await RunAsync(VenvPython, ["-I", BridgePath, .. args], timeout, ct);
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(stdout);
        }
        catch (JsonException)
        {
            throw new IosException(IosErrorKind.Failed, $"The iPhone bridge failed: {Tail(stderr)}");
        }

        if (node is JsonObject obj && obj["error"] is { } error)
            throw new IosException(KindOf(error.GetValue<string>()), obj["message"]?.GetValue<string>() ?? "");
        return node ?? throw new IosException(IosErrorKind.Failed, "The iPhone bridge returned nothing.");
    }

    internal static IosErrorKind KindOf(string error) => error switch
    {
        "no-driver" => IosErrorKind.NoDriver,
        "no-device" => IosErrorKind.NoDevice,
        "locked" => IosErrorKind.Locked,
        "trust-pending" => IosErrorKind.TrustPending,
        "trust-denied" => IosErrorKind.TrustDenied,
        "not-paired" => IosErrorKind.NotPaired,
        _ => IosErrorKind.Failed
    };

    // The script ships inside the app (a single-file build has no folder to keep it in) and is
    // rewritten whenever it differs, so an update of Iconoclast updates the bridge too.
    private void WriteBridge()
    {
        using var stream = typeof(PyMobileDeviceService).Assembly.GetManifestResourceStream("Iconoclast.Ios.ios_bridge.py")!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var script = reader.ReadToEnd();
        if (!File.Exists(BridgePath) || File.ReadAllText(BridgePath, Encoding.UTF8) != script)
            File.WriteAllText(BridgePath, script, new UTF8Encoding(false));
    }

    // The Windows launcher first, asking for versions pymobiledevice3 is known to install on: the
    // newest Python can lack ready-built packages for some of its parts for months. Then any
    // Python on PATH. The "python.exe" Windows keeps in WindowsApps only opens the Microsoft
    // Store, so it does not count.
    private static readonly (string File, string[] Args)[] PythonCandidates =
    [
        ("py", ["-3.13"]), ("py", ["-3.12"]), ("py", ["-3.11"]), ("py", ["-3.10"]),
        ("py", ["-3"]), ("python", []), ("python3", [])
    ];

    private static string? FindSystemPython()
    {
        foreach (var (file, args) in PythonCandidates)
        {
            try
            {
                var (stdout, _, exit) = RunAsync(file,
                        [.. args, "-c", "import sys; print(sys.executable if sys.version_info >= (3, 9) else '')"],
                        TimeSpan.FromSeconds(10), CancellationToken.None)
                    .GetAwaiter().GetResult();
                var path = stdout.Trim();
                if (exit == 0 && path.Length > 0 && !path.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
                    return path;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IosException)
            {
                // Not installed under this name.
            }
        }
        return null;
    }

    private static async Task RunCheckedAsync(string file, string[] args, TimeSpan timeout, CancellationToken ct)
    {
        var (_, stderr, exit) = await RunAsync(file, args, timeout, ct);
        if (exit != 0)
            throw new IosException(IosErrorKind.Failed, $"Setting up iPhone support failed: {Tail(stderr)}");
    }

    private static async Task<(string Stdout, string Stderr, int ExitCode)> RunAsync(
        string file, string[] args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = file,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["NO_COLOR"] = "1";

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        using var proc = Process.Start(psi)!;
        using var kill = timeoutCts.Token.Register(() =>
        {
            try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* already exited */ }
        });

        var stdout = proc.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = proc.StandardError.ReadToEndAsync(CancellationToken.None);
        await proc.WaitForExitAsync(CancellationToken.None);
        if (timeoutCts.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            throw new IosException(IosErrorKind.Failed, "The iPhone did not answer in time. Unlock it and try again.");
        }
        return (await stdout, await stderr, proc.ExitCode);
    }

    private static string Tail(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length == 0 ? "no details" : string.Join(" ", lines.TakeLast(2));
    }

    private sealed record DeviceDto(string Udid, string? Name, string? ProductType, string? Version, string? Connection, bool Paired);

    private sealed record OverviewDto(string? Name, string? ProductType, string? Version, string? Build, IosStorage? Storage, IosBattery? Battery);
}
