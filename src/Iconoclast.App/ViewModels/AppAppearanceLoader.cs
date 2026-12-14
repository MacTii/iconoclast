using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;

namespace Iconoclast.App.ViewModels;

// Fills app rows with their launcher name and icon, read from each APK on the device.
// Rows scrolled into view are served first; a background pass then walks the whole list so names
// are there for searching and sorting too. Results are cached on disk per package, so later
// sessions show them instantly instead of re-reading every APK.
public sealed partial class AppAppearanceLoader
{
    // Bump the version whenever extraction changes, so stale (possibly wrong) results are dropped.
    private static readonly string CacheDir = Path.Combine(Path.GetTempPath(), "iconoclast-appearance", "v3");
    private const int IconWidth = 48;

    private readonly DeviceManager _manager;

    // Caps concurrent APK reads so the device and the UI stay responsive while scrolling.
    private readonly SemaphoreSlim _gate = new(4, 4);
    private CancellationTokenSource _session = new();

    public AppAppearanceLoader(DeviceManager manager) => _manager = manager;

    // Abandon work for the previous app list (device switched or list reloaded).
    public void Reset()
    {
        _session.Cancel();
        _session.Dispose();
        _session = new CancellationTokenSource();
    }

    public void Request(string serial, AppRowViewModel row)
    {
        if (TryClaim(row))
            _ = LoadAsync(serial, row, _session.Token);
    }

    // Sequential on purpose: it occupies at most one read slot, leaving the rest to visible rows.
    public async Task PrefetchAsync(string serial, IReadOnlyList<AppRowViewModel> rows)
    {
        var token = _session.Token;
        foreach (var row in rows)
        {
            if (token.IsCancellationRequested)
                return;
            if (TryClaim(row))
                await LoadAsync(serial, row, token);
        }
    }

    private static bool TryClaim(AppRowViewModel row)
    {
        if (row.AppearanceRequested)
            return false;
        row.AppearanceRequested = true;
        return true;
    }

    private async Task LoadAsync(string serial, AppRowViewModel row, CancellationToken ct)
    {
        try
        {
            var appearance = await ReadCacheAsync(row.PackageName, ct);
            if (appearance is null)
            {
                await _gate.WaitAsync(ct);
                try { appearance = await _manager.GetAppAppearanceAsync(serial, row.PackageName, row.ApkPath, ct); }
                finally { _gate.Release(); }

                // Null means the APK could not be read right now: show nothing, cache nothing,
                // and let a later session try again.
                if (appearance is null)
                    return;
                await WriteCacheAsync(row.PackageName, appearance, ct);
            }

            var icon = appearance.Icon is { Length: > 0 } bytes ? Decode(bytes) : null;
            Dispatcher.UIThread.Post(() =>
            {
                if (appearance.Label is { } label)
                    row.Label = label;
                if (icon is not null)
                    row.Icon = icon;
            });
        }
        catch (OperationCanceledException)
        {
            // The list this row belonged to was replaced.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A cache file that cannot be read or written only costs the cache, not the row.
        }
    }

    private static Bitmap? Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            return Bitmap.DecodeToWidth(stream, IconWidth);
        }
        catch (Exception)
        {
            // Avalonia throws assorted exception types for undecodable images; the monogram stays.
            return null;
        }
    }

    // The .label file doubles as the "resolved" marker (it may be empty when the app has no
    // label); the icon is optional. It is written last, so a crash mid-write is just a cache miss.
    private static async Task<AppAppearance?> ReadCacheAsync(string package, CancellationToken ct)
    {
        if (CachePath(package, ".label") is not { } labelFile || !File.Exists(labelFile))
            return null;

        var label = await File.ReadAllTextAsync(labelFile, ct);
        var iconFile = CachePath(package, ".img")!;
        var icon = File.Exists(iconFile) ? await File.ReadAllBytesAsync(iconFile, ct) : null;
        return new AppAppearance(label.Length == 0 ? null : label, icon);
    }

    private static async Task WriteCacheAsync(string package, AppAppearance appearance, CancellationToken ct)
    {
        if (CachePath(package, ".label") is not { } labelFile)
            return;

        Directory.CreateDirectory(CacheDir);
        if (appearance.Icon is { Length: > 0 } icon)
            await File.WriteAllBytesAsync(CachePath(package, ".img")!, icon, ct);
        await File.WriteAllTextAsync(labelFile, appearance.Label ?? "", ct);
    }

    // Package names come from the device, so they are validated before becoming file names:
    // anything outside Android's own package-name alphabet (e.g. "../") is never cached.
    private static string? CachePath(string package, string extension) =>
        PackageNamePattern().IsMatch(package) ? Path.Combine(CacheDir, package + extension) : null;

    [GeneratedRegex(@"^[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)*$")]
    private static partial Regex PackageNamePattern();
}
