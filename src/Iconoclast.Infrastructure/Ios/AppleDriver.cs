using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using Iconoclast.Application.Ios;
using Microsoft.Win32;

namespace Iconoclast.Infrastructure.Ios;

// Apple Mobile Device Support: the USB driver for iPhones and usbmuxd, the service every iPhone
// tool on Windows talks through. Apple publishes it only inside the iTunes installer, which can
// unpack its parts without installing anything, so Iconoclast installs that one part and throws
// the rest of iTunes away.
internal static class AppleDriver
{
    private const string InstallerUrl = "https://www.apple.com/itunes/download/win64";
    private const string PackageName = "AppleMobileDeviceSupport64.msi";
    private const string Publisher = "Apple Inc.";
    private const int UsbmuxPort = 27015;

    // Installed on its own or with iTunes it is a Windows service; Apple Devices from the Microsoft
    // Store runs it from its package instead, and only once the user has signed in.
    public static bool IsInstalled()
    {
        if (!OperatingSystem.IsWindows())
            return true;
        if (IsServiceAnswering())
            return true;
        using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Apple Mobile Device Service");
        if (service is not null)
            return true;
        using var packages = Registry.CurrentUser.OpenSubKey(
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
        return packages?.GetSubKeyNames().Any(name => name.StartsWith("AppleInc.AppleDevices_", StringComparison.Ordinal)) == true;
    }

    public static async Task InstallAsync(string workFolder, IProgress<string>? progress, CancellationToken ct)
    {
        var folder = Path.Combine(workFolder, "apple-driver");
        Download.TryDelete(folder);
        Directory.CreateDirectory(folder);
        try
        {
            var installer = Path.Combine(folder, "iTunes64Setup.exe");
            var lastPercent = -1;
            await Download.ToFileAsync(InstallerUrl, installer, progress is null ? null : new Progress<double>(fraction =>
            {
                var percent = (int)(fraction * 100);
                if (percent == lastPercent)
                    return;
                lastPercent = percent;
                progress.Report(string.Create(CultureInfo.InvariantCulture,
                    $"Downloading Apple's iPhone driver, which comes inside the iTunes installer (about 200 MB): {percent}%"));
            }), ct);
            RequireApple(installer);

            progress?.Report("Taking the driver out of Apple's installer; iTunes itself is not installed…");
            var parts = Path.Combine(folder, "parts");
            // The installer silently extracts nothing, and still exits with 0, into a folder that does not exist.
            Directory.CreateDirectory(parts);
            await RunAsync(installer, $"/extract \"{parts}\"", elevated: false, TimeSpan.FromMinutes(5), ct);
            var package = Path.Combine(parts, PackageName);
            if (!File.Exists(package))
                throw new IosException(IosErrorKind.Failed, "Apple's installer no longer contains the iPhone driver package.");
            RequireApple(package);

            progress?.Report("Installing Apple's iPhone driver. Windows asks for permission first…");
            var exit = await RunAsync("msiexec.exe", $"/i \"{package}\" /passive /norestart", elevated: true, TimeSpan.FromMinutes(10), ct);
            // 3010: installed, and Windows would like a restart; the service usually runs without one.
            if (exit is not (0 or 3010))
                throw new IosException(IosErrorKind.Failed, exit == 1602
                    ? "Installing Apple's iPhone driver was cancelled."
                    : $"Installing Apple's iPhone driver failed (Windows Installer error {exit}).");

            if (!await WaitForServiceAsync(TimeSpan.FromSeconds(30), ct))
                progress?.Report("The driver is installed. If the iPhone does not show up, restart Windows.");
        }
        finally
        {
            Download.TryDelete(folder);
        }
    }

    private static void RequireApple(string path)
    {
        if (!Authenticode.IsSignedBy(path, Publisher))
            throw new IosException(IosErrorKind.Failed,
                $"{Path.GetFileName(path)} is not signed by Apple, so Iconoclast did not run it.");
    }

    private static async Task<int> RunAsync(string file, string arguments, bool elevated, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = elevated,
            CreateNoWindow = !elevated,
            Verb = elevated ? "runas" : ""
        };
        Process process;
        try
        {
            process = Process.Start(psi)!;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new IosException(IosErrorKind.Failed,
                "Windows did not get permission to install Apple's iPhone driver. Try again and click Yes.");
        }

        using (process)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new IosException(IosErrorKind.Failed, $"{Path.GetFileName(file)} did not finish in time.");
            }
            return process.ExitCode;
        }
    }

    private static async Task<bool> WaitForServiceAsync(TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (IsServiceAnswering())
                return true;
            await Task.Delay(1000, ct);
        }
        return false;
    }

    private static bool IsServiceAnswering()
    {
        try
        {
            using var client = new TcpClient();
            return client.ConnectAsync("127.0.0.1", UsbmuxPort).Wait(TimeSpan.FromMilliseconds(300)) && client.Connected;
        }
        catch (Exception ex) when (ex is SocketException or AggregateException)
        {
            return false;
        }
    }
}
