using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Iconoclast.Application.Ios;
using Iconoclast.Domain.Ios;

namespace Iconoclast.Infrastructure.Ios;

// Talks to iPhones by running ios_bridge.py with a Python that has pymobiledevice3. Iconoclast
// downloads a Python of its own and keeps pymobiledevice3 in a virtual environment beside it, so
// nothing is installed into a Python the user may have and removing the folder removes it all.
internal sealed class PyMobileDeviceService : IIosDeviceService
{
    // Pinned: the bridge relies on its API, which changes between major versions.
    internal const string LibraryVersion = "11.77.5";

    // python.org's own build for NuGet: a complete Python in a zip, with no installer to run.
    // 3.13 because pymobiledevice3's compiled parts are published for it. The hash is pinned so
    // a changed file is never run.
    private const string PythonVersion = "3.13.17";
    private const string PythonUrl = $"https://api.nuget.org/v3-flatcontainer/python/{PythonVersion}/python.{PythonVersion}.nupkg";
    private const string PythonSha512 =
        "0e667928bb4f19573c6cd88f65133b2e07b243a5c716f335b56aa66bb9ec6f82328256d22c3a29e23a0276ac5c6a6d786211feab524890ad1e56629196c6b29c";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _root;

    public PyMobileDeviceService(string? root = null) =>
        _root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Iconoclast", "ios");

    private string PythonFolder => Path.Combine(_root, "python");
    private string PrivatePython => Path.Combine(PythonFolder, "python.exe");
    private string VenvPython => Path.Combine(_root, "venv", "Scripts", "python.exe");
    private string LibraryFolder => Path.Combine(_root, "venv", "Lib", "site-packages", "pymobiledevice3");
    private string BridgePath => Path.Combine(_root, "ios_bridge.py");

    private bool HasLibrary => File.Exists(VenvPython) && Directory.Exists(LibraryFolder);

    // pip leaves a "pymobiledevice3-<version>.dist-info" folder beside the package.
    private bool HasPinnedLibrary =>
        Directory.Exists(Path.Combine(Path.GetDirectoryName(LibraryFolder)!, $"pymobiledevice3-{LibraryVersion}.dist-info"));

    public IosSetupParts MissingParts =>
        (!HasLibrary ? IosSetupParts.Library : HasPinnedLibrary ? IosSetupParts.None : IosSetupParts.LibraryUpdate)
        | (AppleDriver.IsInstalled() ? IosSetupParts.None : IosSetupParts.AppleDriver);

    public async Task SetUpAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_root);
        if (!HasPinnedLibrary)
            await InstallLibraryAsync(progress, ct);
        if (!AppleDriver.IsInstalled())
        {
            try
            {
                await AppleDriver.InstallAsync(_root, progress, ct);
            }
            catch (HttpRequestException ex)
            {
                throw new IosException(IosErrorKind.Failed, $"Could not download Apple's iPhone driver: {ex.Message}");
            }
        }
        progress?.Report("iPhone support is ready. Plug in the iPhone and unlock it.");
    }

    private async Task InstallLibraryAsync(IProgress<string>? progress, CancellationToken ct)
    {
        if (!File.Exists(VenvPython))
        {
            if (!File.Exists(PrivatePython))
            {
                progress?.Report($"Downloading Python {PythonVersion} for Iconoclast (15 MB)…");
                await DownloadPythonAsync(ct);
            }
            progress?.Report("Creating a Python environment for Iconoclast…");
            await RunCheckedAsync(PrivatePython, ["-I", "-m", "venv", Path.Combine(_root, "venv")], TimeSpan.FromMinutes(3), ct);
        }

        progress?.Report(HasLibrary
            ? $"Updating pymobiledevice3 to {LibraryVersion}…"
            : $"Downloading pymobiledevice3 {LibraryVersion} and its parts, about 300 MB…");
        await RunCheckedAsync(VenvPython,
            ["-m", "pip", "install", "--disable-pip-version-check", "--no-input", $"pymobiledevice3=={LibraryVersion}"],
            TimeSpan.FromMinutes(15), ct);
    }

    private async Task DownloadPythonAsync(CancellationToken ct)
    {
        var package = Path.Combine(_root, "python.nupkg");
        var staging = PythonFolder + ".download";
        try
        {
            await Download.ToFileAsync(PythonUrl, package, null, ct);
            await using (var stream = File.OpenRead(package))
            {
                var hash = Convert.ToHexStringLower(await SHA512.HashDataAsync(stream, ct));
                if (hash != PythonSha512)
                    throw new IosException(IosErrorKind.Failed, "The Python download did not match the expected file, so it was not used.");
            }

            Download.TryDelete(staging);
            Directory.CreateDirectory(staging);
            var stagingRoot = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
            using (var zip = ZipFile.OpenRead(package))
            {
                // The Python itself is under tools/; the rest is NuGet's packaging.
                foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("tools/", StringComparison.Ordinal) && e.Name.Length > 0))
                {
                    var target = Path.GetFullPath(Path.Combine(staging, entry.FullName["tools/".Length..]));
                    if (!target.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                        continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                }
            }
            Download.TryDelete(PythonFolder);
            Directory.Move(staging, PythonFolder);
        }
        catch (HttpRequestException ex)
        {
            throw new IosException(IosErrorKind.Failed, $"Could not download Python: {ex.Message}");
        }
        finally
        {
            Download.TryDelete(package);
            Download.TryDelete(staging);
        }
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
        if (!HasLibrary)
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
