using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Domain.Files;
using Iconoclast.Domain.Messaging;
using Iconoclast.Domain.Security;

namespace Iconoclast.Infrastructure.Demo;

// Fake device with sample data. Lets you view and click the UI without a phone
// connected (--demo mode). Changes are in-memory only.
internal sealed class DemoDeviceService : IDeviceService
{
    private const string Serial = "demo-pixel-7";
    private readonly Dictionary<string, AppState> _states = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deletedFiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(string Name, bool IsDir, long? Size)>> _addedFiles = new(StringComparer.Ordinal);

    public DemoDeviceService()
    {
        foreach (var (pkg, _, _, state) in Seed)
            _states[pkg] = state;
    }

    public Task<IReadOnlyList<Device>> GetDevicesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<Device>>(
        [
            new Device
            {
                Serial = Serial,
                Manufacturer = "Google",
                Model = "Pixel 7",
                AndroidVersion = "14",
                SdkLevel = 34,
                State = DeviceConnectionState.Online
            }
        ]);

    public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(string serial, CancellationToken ct = default)
    {
        var apps = Seed
            .Select(s => new InstalledApp
            {
                PackageName = s.Package,
                Label = s.Label,
                Type = s.Type,
                State = _states[s.Package],
                ApkPath = $"/data/app/{s.Package}/base.apk",
                SizeBytes = (StableHash(s.Package) % 240 + 8) * 1024L * 1024L,
                DataBytes = (StableHash(s.Package + "data") % 400 + 1) * 1024L * 1024L,
                CacheBytes = (StableHash(s.Package + "cache") % 60) * 1024L * 1024L
            })
            .ToList();
        return Task.FromResult<IReadOnlyList<InstalledApp>>(apps);
    }

    // string.GetHashCode is randomized per process, which would make demo sizes (and README
    // screenshots) change on every launch.
    private static long StableHash(string text) =>
        text.Aggregate(17L, (hash, c) => (hash * 31 + c) % 1_000_003);

    public Task UninstallForUserAsync(string serial, string packageName, CancellationToken ct = default)
        => Set(packageName, AppState.UninstalledForUser);

    public Task ReinstallAsync(string serial, string packageName, CancellationToken ct = default)
        => Set(packageName, AppState.Enabled);

    public Task DisableAsync(string serial, string packageName, CancellationToken ct = default)
        => Set(packageName, AppState.Disabled);

    public Task EnableAsync(string serial, string packageName, CancellationToken ct = default)
        => Set(packageName, AppState.Enabled);

    // A demo app removed earlier comes back from its placeholder copy (see BackupApkAsync), whose
    // folder is named after the package; anything else needs a real phone.
    public Task<string?> GetHardwareSerialAsync(string serial, CancellationToken ct = default)
        => Task.FromResult<string?>(serial);

    public Task<string?> GetInstallerAsync(string serial, string packageName, CancellationToken ct = default)
        => Task.FromResult<string?>("com.android.vending");

    public Task InstallAsync(string serial, IReadOnlyList<string> localApks, string? installer = null, CancellationToken ct = default)
    {
        var package = localApks.Select(p => Path.GetFileName(Path.GetDirectoryName(p))).Distinct().SingleOrDefault();
        if (package is null || !_states.ContainsKey(package))
            throw new InvalidOperationException("Installing APKs needs a real phone; demo mode has none.");
        return Set(package, AppState.Enabled);
    }

    public Task UninstallAsync(string serial, string packageName, CancellationToken ct = default)
        => Set(packageName, AppState.UninstalledForUser);

    public Task TrimCachesAsync(string serial, CancellationToken ct = default) => Task.CompletedTask;

    public Task<BatteryReport> GetBatteryAsync(string serial, CancellationToken ct = default)
        => Task.FromResult(new BatteryReport
        {
            LevelPercent = 83,
            TemperatureDeciCelsius = 298,
            Status = "Discharging",
            Health = "Good",
            Technology = "Li-ion",
            VoltageMilliVolts = 4187
        });

    public Task<StorageReport> GetStorageAsync(string serial, CancellationToken ct = default)
        => Task.FromResult(new StorageReport
        {
            TotalBytes = 128L * 1024 * 1024 * 1024,
            UsedBytes = 86L * 1024 * 1024 * 1024,
            FreeBytes = 42L * 1024 * 1024 * 1024
        });

    public Task<MemoryReport> GetMemoryAsync(string serial, CancellationToken ct = default)
        => Task.FromResult(new MemoryReport
        {
            TotalBytes = 8L * 1024 * 1024 * 1024,
            AvailableBytes = 4900L * 1024 * 1024
        });

    public Task<string> RunShellAsync(string serial, string command, CancellationToken ct = default)
        => Task.FromResult($"demo-pixel-7:/ $ {command}\n(demo mode — connect a real device to run shell commands)");

    public Task<IReadOnlyList<DeviceSpec>> GetSpecificationAsync(string serial, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DeviceSpec>>(
        [
            new("Manufacturer", "Google"),
            new("Model", "Pixel 7"),
            new("Code name", "panther"),
            new("Android", "14"),
            new("API level", "34"),
            new("Security patch", "2026-11-05"),
            new("Build", "UP1A.231105.003"),
            new("Chipset", "Google Tensor G2"),
            new("CPU ABI", "arm64-v8a"),
            new("CPU cores", "8"),
            new("Kernel", "5.10.157-android13-g1234567"),
            new("Baseband", "g5300g-230101-231012-B-10234567"),
            new("Resolution", "1080x2400"),
            new("Density", "420 dpi"),
            new("Battery voltage", "4.21 V"),
            new("Battery type", "Li-ion"),
            new("Encryption", "Encrypted (file)"),
            new("SELinux", "Enforcing"),
            new("Secure boot", "Locked (verified)"),
            new("Bootloader", "cloudripper-1.2-9876543"),
            new("Build date", "Mon Nov  5 12:00:00 UTC 2026"),
            new("Serial", "1A2B3C4D5E"),
            new("Uptime", "1d 4h 37m"),
        ]);

    public Task<IReadOnlyList<RemoteFile>> ListDirectoryAsync(string serial, string path, CancellationToken ct = default)
    {
        var key = string.IsNullOrWhiteSpace(path) || path == "/" ? "/sdcard" : path.TrimEnd('/');
        var entries = FakeTree.TryGetValue(key, out var e) ? e.AsEnumerable() : [];
        if (_addedFiles.TryGetValue(key, out var added))
            entries = entries.Concat(added);

        return Task.FromResult<IReadOnlyList<RemoteFile>>(
            entries
                .Where(x => !_deletedFiles.Contains($"{key}/{x.Name}"))
                .Select(x => new RemoteFile { Name = x.Name, Path = $"{key}/{x.Name}", IsDirectory = x.IsDir, SizeBytes = x.Size })
                .OrderByDescending(f => f.IsDirectory)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList());
    }

    public Task<IReadOnlyList<RemoteFileStat>> ListFilesAsync(string serial, string directory, CancellationToken ct = default)
    {
        var start = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        IReadOnlyList<RemoteFileStat> files = directory.TrimEnd('/') switch
        {
            "/sdcard/DCIM" => Enumerable.Range(1, 48)
                .Select(i => new RemoteFileStat($"/sdcard/DCIM/Camera/IMG_20260{6 + i / 10}{10 + i % 18:00}_{i:0000}.jpg",
                    2_400_000 + i * 37_000, start.AddDays(i * 3)))
                .ToList(),
            "/sdcard/Pictures" => Enumerable.Range(1, 6)
                .Select(i => new RemoteFileStat($"/sdcard/Pictures/Screenshots/Screenshot_{i:000}.png", 410_000 + i * 9_000, start.AddDays(i * 20)))
                .ToList(),
            _ => []
        };
        var root = directory.TrimEnd('/') + "/";
        var pushed = _addedFiles.SelectMany(folder => folder.Value
            .Where(f => !f.IsDir)
            .Select(f => new RemoteFileStat($"{folder.Key}/{f.Name}", f.Size ?? 0, start)))
            .Where(f => f.Path.StartsWith(root, StringComparison.Ordinal));
        return Task.FromResult<IReadOnlyList<RemoteFileStat>>(
            files.Concat(pushed).DistinctBy(f => f.Path).Where(f => !_deletedFiles.Contains(f.Path)).ToList());
    }

    public async Task PushFilesAsync(string serial, IReadOnlyList<string> localPaths, string remoteDirectory, CancellationToken ct = default)
    {
        foreach (var path in localPaths)
            await PushAsync(serial, path, remoteDirectory, ct);
    }

    public Task PullFilesAsync(string serial, IReadOnlyList<string> remotePaths, string localDirectory, CancellationToken ct = default)
        => Task.Delay(40 * remotePaths.Count, ct); // demo: nothing is transferred, but it takes a moment

    // Demo: no real bytes, but a file of the listed size, so code that checks a copy arrived whole
    // behaves as it would with a phone.
    public Task PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default)
    {
        if (DemoFolderFiles().FirstOrDefault(f => f.Path == remotePath) is { } file)
        {
            using var stream = System.IO.File.Create(localPath);
            stream.SetLength(file.Bytes);
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<RemoteFileStat>> ListFolderFilesAsync(string serial, string directory, CancellationToken ct = default)
    {
        var key = directory.TrimEnd('/');
        IReadOnlyList<RemoteFileStat> files = DemoFolderFiles()
            .Where(f => f.Path[..f.Path.LastIndexOf('/')] == key && !_deletedFiles.Contains(f.Path))
            .Concat(_addedFiles.TryGetValue(key, out var added)
                ? added.Where(a => !a.IsDir && !DemoFolderFiles().Any(f => f.Path == $"{key}/{a.Name}"))
                    .Select(a => new RemoteFileStat($"{key}/{a.Name}", a.Size ?? 0, DateTimeOffset.UtcNow))
                : [])
            .ToList();
        return Task.FromResult(files);
    }

    public Task RestoreFileDetailsAsync(string serial, string remotePath, DateTimeOffset modified, CancellationToken ct = default)
    {
        _deletedFiles.Remove(remotePath);
        return Task.CompletedTask;
    }

    private static IEnumerable<RemoteFileStat> DemoFolderFiles()
    {
        var start = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        return Enumerable.Range(1, 48)
            .Select(i => new RemoteFileStat($"/sdcard/DCIM/Camera/IMG_20260{6 + i / 10}{10 + i % 18:00}_{i:0000}.jpg",
                2_400_000 + i * 37_000, start.AddDays(i * 3)))
            .Concat(Enumerable.Range(1, 6)
                .Select(i => new RemoteFileStat($"/sdcard/Pictures/Screenshots/Screenshot_{i:000}.png", 410_000 + i * 9_000, start.AddDays(i * 20))));
    }

    // Demo: emit a believable logcat stream so the Logcat tab is explorable offline.
    public async IAsyncEnumerable<string> StreamLogcatAsync(
        string serial,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        (string Level, string Tag, string Message)[] samples =
        [
            ("I", "ActivityManager", "Start proc com.android.settings for activity"),
            ("D", "WifiService", "setWifiEnabled: true, package=android"),
            ("I", "art", "Background concurrent copying GC freed 42MB"),
            ("W", "BatteryStatsService", "Unable to read battery charge counter"),
            ("D", "AudioManager", "getStreamVolume: STREAM_MUSIC level=9"),
            ("E", "AndroidRuntime", "Caught exception in background thread (demo)"),
            ("I", "PackageManager", "Scanning package com.facebook.katana"),
            ("V", "InputDispatcher", "Delivering touch event to Window{demo}"),
            ("W", "System", "ClassLoader referenced unknown path (demo)"),
            ("I", "ConnectivityService", "Network connected: WIFI"),
        ];

        var rnd = new Random(1234);
        var i = 0;
        while (!ct.IsCancellationRequested)
        {
            var s = samples[i % samples.Length];
            var pid = 1200 + (i % 40);
            var tid = pid + (i % 7);
            yield return $"{DateTime.Now:MM-dd HH:mm:ss.fff} {pid,5} {tid,5} {s.Level} {s.Tag}: {s.Message}";
            i++;
            try { await Task.Delay(220 + rnd.Next(260), ct); }
            catch (OperationCanceledException) { yield break; }
        }
    }

    // Demo: no real capture — the Screen tab shows a placeholder and a note instead.
    public Task CaptureScreenshotAsync(string serial, string localPath, CancellationToken ct = default) => Task.CompletedTask;
    public Task StartScreenRecordingAsync(string serial, CancellationToken ct = default) => Task.CompletedTask;
    public Task StopScreenRecordingAsync(string serial, string localPath, CancellationToken ct = default) => Task.CompletedTask;

    public Task<string> ConnectOverWifiAsync(string serial, CancellationToken ct = default)
        => Task.FromResult(serial.Contains(':') ? serial : "192.168.1.50:5555");
    public Task DisconnectWifiAsync(string endpoint, CancellationToken ct = default) => Task.CompletedTask;
    public Task<string> ConnectToAddressAsync(string address, CancellationToken ct = default)
        => Task.FromResult(address.Contains(':') ? address.Trim() : $"{address.Trim()}:5555");
    public Task<string> PairAndConnectAsync(string pairingAddress, string code, string? connectAddress, CancellationToken ct = default)
        => Task.FromResult(connectAddress ?? "192.168.1.50:41523");
    public Task StartScreenMirrorAsync(string serial, CancellationToken ct = default) => Task.CompletedTask;
    // Grants changed in the demo, so toggling a permission shows its new state on reload.
    private readonly Dictionary<(string Package, string Permission), bool> _grants = [];

    // A plausible spread for the privacy review: what each kind of demo app typically holds.
    private static readonly Dictionary<string, string[]> DemoGrants = new(StringComparer.Ordinal)
    {
        ["com.facebook.katana"] = ["ACCESS_FINE_LOCATION", "CAMERA", "RECORD_AUDIO", "READ_CONTACTS", "READ_EXTERNAL_STORAGE"],
        ["com.facebook.appmanager"] = ["READ_PHONE_STATE", "REQUEST_INSTALL_PACKAGES"],
        ["com.netflix.mediaclient"] = ["READ_EXTERNAL_STORAGE"],
        ["com.microsoft.skydrive"] = ["READ_EXTERNAL_STORAGE", "WRITE_EXTERNAL_STORAGE", "CAMERA"],
        ["com.google.android.apps.tachyon"] = ["CAMERA", "RECORD_AUDIO", "READ_CONTACTS", "READ_PHONE_STATE"],
        ["com.google.android.googlequicksearchbox"] = ["ACCESS_FINE_LOCATION", "RECORD_AUDIO", "READ_CONTACTS", "READ_CALENDAR", "PACKAGE_USAGE_STATS"],
        ["com.android.chrome"] = ["ACCESS_COARSE_LOCATION", "CAMERA", "RECORD_AUDIO"],
        ["com.spotify.music"] = ["RECORD_AUDIO", "READ_EXTERNAL_STORAGE"],
        ["com.whatsapp"] = ["READ_CONTACTS", "CAMERA", "RECORD_AUDIO", "ACCESS_FINE_LOCATION", "READ_PHONE_STATE"],
        ["com.miui.analytics"] = ["READ_PHONE_STATE", "ACCESS_COARSE_LOCATION"],
        ["com.miui.msa.global"] = ["SYSTEM_ALERT_WINDOW", "READ_PHONE_STATE"],
        ["com.android.phone"] = ["CALL_PHONE", "READ_CONTACTS", "READ_CALL_LOG", "SEND_SMS"],
        [SideloadedDemoApp] = ["READ_SMS", "RECEIVE_SMS", "ACCESS_FINE_LOCATION", "RECORD_AUDIO", "SYSTEM_ALERT_WINDOW"]
    };

    public Task<IReadOnlyDictionary<string, IReadOnlyList<AppPermission>>> GetAllPermissionsAsync(string serial, CancellationToken ct = default)
    {
        const string p = "android.permission.";
        var special = new HashSet<string> { "SYSTEM_ALERT_WINDOW", "PACKAGE_USAGE_STATS", "REQUEST_INSTALL_PACKAGES" };
        IReadOnlyDictionary<string, IReadOnlyList<AppPermission>> result = DemoGrants.ToDictionary(
            app => app.Key,
            app => (IReadOnlyList<AppPermission>)app.Value
                .Select(name => new AppPermission(p + name,
                    _grants.GetValueOrDefault((app.Key, p + name), true),
                    IsSensitive: true,
                    IsRuntime: !special.Contains(name)))
                .ToList());
        return Task.FromResult(result);
    }

    public Task ForceStopAsync(string serial, string packageName, CancellationToken ct = default)
    {
        _stopped.Add(packageName);
        return Task.CompletedTask;
    }

    public Task SetPermissionAsync(string serial, string packageName, string permission, bool granted, CancellationToken ct = default)
    {
        _grants[(packageName, permission)] = granted;
        return Task.CompletedTask;
    }

    public async Task<AppDetails> GetAppDetailsAsync(string serial, string package, CancellationToken ct = default)
    {
        const string p = "android.permission.";
        var details = new AppDetails
        {
            VersionName = "412.0.0.31.104",
            VersionCode = 412003104,
            MinSdk = 28,
            TargetSdk = 34,
            FirstInstalled = new DateTime(2026, 1, 12, 9, 30, 0),
            LastUpdated = new DateTime(2026, 11, 28, 18, 4, 0),
            Installer = package == SideloadedDemoApp ? null : "com.android.vending",
            MemoryBytes = 184L * 1024 * 1024,
            Permissions =
            [
                new AppPermission(p + "ACCESS_FINE_LOCATION", true, true, true),
                new AppPermission(p + "CAMERA", true, true, true),
                new AppPermission(p + "READ_CONTACTS", true, true, true),
                new AppPermission(p + "RECORD_AUDIO", false, true, true),
                new AppPermission(p + "READ_PHONE_STATE", false, true, true),
                new AppPermission(p + "INTERNET", true, false, false),
                new AppPermission(p + "RECEIVE_BOOT_COMPLETED", true, false, false),
                new AppPermission(p + "WAKE_LOCK", true, false, false)
            ]
        };

        // Apps with a privacy profile show that same profile here, so the panel agrees with the
        // Privacy and Security tabs; the rest share the generic list.
        if ((await GetAllPermissionsAsync(serial, ct)).TryGetValue(package, out var profile))
            return details with { Permissions = [.. profile, .. details.Permissions.Where(x => !x.IsSensitive)] };

        return details with
        {
            Permissions = details.Permissions
                .Select(x => _grants.TryGetValue((package, x.Name), out var granted) ? x with { Granted = granted } : x)
                .ToList()
        };
    }

    public async Task<SecuritySnapshot> GetSecuritySnapshotAsync(string serial, CancellationToken ct = default)
    {
        var permissions = await GetAllPermissionsAsync(serial, ct);
        return new SecuritySnapshot
        {
            SecurityPatch = "2026-11-01",
            Encrypted = true,
            AppVerificationOn = true,
            DefaultSmsApp = "com.google.android.apps.messaging",
            AccessibilityServices = new HashSet<string> { SideloadedDemoApp },
            NotificationListeners = new HashSet<string> { SideloadedDemoApp },
            LauncherPackages = Seed.Select(s => s.Package).Where(p => p != SideloadedDemoApp).ToHashSet(),
            Packages = Seed.ToDictionary(s => s.Package, s => new AppDetails
            {
                Installer = s.Type == AppType.User && s.Package != SideloadedDemoApp ? "com.android.vending" : null,
                Permissions = permissions.GetValueOrDefault(s.Package) ?? []
            })
        };
    }

    // Fictional people and scams: UK 07700 900xxx is reserved for drama, the rest are made up.
    public Task<IReadOnlyList<SmsMessage>?> GetTextMessagesAsync(string serial, CancellationToken ct = default)
    {
        var now = DateTimeOffset.Now;
        IReadOnlyList<SmsMessage> texts =
        [
            new("+447700900123", now.AddHours(-3), true,
                "Your parcel could not be delivered. Pay the 1.99 redelivery fee within 24h: bit.ly/3pkgFee"),
            new("+447700900511", now.AddDays(-1), true,
                "Your bank account will be suspended today. Confirm your details at secure-bank-login.top"),
            new("+447700900512", now.AddDays(-2), true,
                "Hi, it's Kate, this is my new number. Photos from the weekend: www.photo-share.site/k7"),
            new("+447700900200", now.AddDays(-2).AddHours(4), true, "Dinner at 6? Recipe: www.example.com/soup"),
            new("MyBank", now.AddDays(-4), true, "Your one-time code is 482913. Never share it with anyone."),
            new("7255", now.AddDays(-9), false, "YES"),
            new("7255", now.AddDays(-16), false, "YES"),
            new("+447700900200", now.AddDays(-3), false, "See you on Sunday!"),
            new("+447700900200", now.AddDays(-2).AddHours(5), false, "Yes, we'll be there. Should I bring anything?"),
            new("+447700900200", now.AddDays(-2).AddHours(6), true, "Just yourselves :)"),
            new("07700 900678", now.AddHours(-26), true, "Are we still on for the match tomorrow?"),
            new("+447700900678", now.AddHours(-25), false, "Sure, 7pm at the usual place.")
        ];
        return Task.FromResult<IReadOnlyList<SmsMessage>?>(texts);
    }

    private readonly Dictionary<long, NewContact> _addedContacts = [];
    private long _nextRawContactId = 5000;

    public Task<long> AddContactAsync(string serial, NewContact contact, CancellationToken ct = default)
    {
        var id = _nextRawContactId++;
        _addedContacts[id] = contact;
        return Task.FromResult(id);
    }

    public Task RemoveContactsAsync(string serial, IReadOnlyList<long> rawContactIds, CancellationToken ct = default)
    {
        foreach (var id in rawContactIds)
            _addedContacts.Remove(id);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<PhoneContact>?> GetContactsAsync(string serial, CancellationToken ct = default)
    {
        List<PhoneContact> contacts =
        [
            new("Mum", "+44 7700 900200"),
            new("Anna Nowak", "+44 7700 900567"),
            new("Anna (work)", "07700 900567"),
            new("Tom", "+44 7700 900678"),
            new("Tom", "07700900678"),
            new("Dentist", "+44 20 7946 0123"),
            new("Sailing club sat phone", "+882 1612 3456")
        ];
        foreach (var (id, added) in _addedContacts)
            contacts.AddRange(added.Numbers.Select(n => new PhoneContact(added.Name, n, $"added-{id}")));
        return Task.FromResult<IReadOnlyList<PhoneContact>?>(contacts);
    }

    // Demo apps have no APK, so the copy is a small placeholder file; it lets removing a user app,
    // which keeps a copy first, work in demo mode too.
    public async Task<IReadOnlyList<string>> BackupApkAsync(string serial, string package, string localDirectory, CancellationToken ct = default)
    {
        var folder = Directory.CreateDirectory(Path.Combine(localDirectory, package)).FullName;
        var file = Path.Combine(folder, "base.apk");
        await File.WriteAllTextAsync(file, "Iconoclast demo mode: placeholder, not a real APK.", ct);
        return [file];
    }

    // Demo apps already carry their labels and have no real APKs to read icons from.
    public Task<AppAppearance?> GetAppAppearanceAsync(string serial, string package, string? apkPath, CancellationToken ct = default)
        => Task.FromResult<AppAppearance?>(null);

    public Task PushAsync(string serial, string localPath, string remoteDirectory, CancellationToken ct = default)
    {
        var key = remoteDirectory.TrimEnd('/');
        _deletedFiles.Remove($"{key}/{System.IO.Path.GetFileName(localPath)}");
        var name = System.IO.Path.GetFileName(localPath);
        long? size = System.IO.File.Exists(localPath) ? new System.IO.FileInfo(localPath).Length : null;
        if (!_addedFiles.TryGetValue(key, out var list))
            _addedFiles[key] = list = [];
        if (!list.Any(x => x.Name == name))
            list.Add((name, false, size));
        return Task.CompletedTask;
    }

    // Recent use that tells a story next to the grants: the hidden sideloaded app listens and tracks.
    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<PrivacyCategory, TimeSpan>>> GetRecentAccessAsync(
        string serial, CancellationToken ct = default)
    {
        IReadOnlyDictionary<PrivacyCategory, TimeSpan> Uses(params (PrivacyCategory Category, TimeSpan Ago)[] uses) =>
            uses.ToDictionary(u => u.Category, u => u.Ago);

        IReadOnlyDictionary<string, IReadOnlyDictionary<PrivacyCategory, TimeSpan>> recent =
            new Dictionary<string, IReadOnlyDictionary<PrivacyCategory, TimeSpan>>(StringComparer.Ordinal)
            {
                [SideloadedDemoApp] = Uses((PrivacyCategory.Location, TimeSpan.FromMinutes(4)),
                    (PrivacyCategory.Microphone, TimeSpan.FromMinutes(37)), (PrivacyCategory.Sms, TimeSpan.FromHours(2))),
                ["com.facebook.katana"] = Uses((PrivacyCategory.Location, TimeSpan.FromHours(1)),
                    (PrivacyCategory.Camera, TimeSpan.FromDays(6))),
                ["com.whatsapp"] = Uses((PrivacyCategory.Microphone, TimeSpan.FromHours(20)),
                    (PrivacyCategory.Contacts, TimeSpan.FromMinutes(12))),
                ["com.android.chrome"] = Uses((PrivacyCategory.Location, TimeSpan.FromDays(3)))
            };
        return Task.FromResult(recent);
    }

    private readonly HashSet<string> _backgroundRestricted = new(StringComparer.Ordinal);

    private static Dictionary<string, int> DemoUids() =>
        Seed.Select((s, i) => (s.Package, Uid: 10_100 + i)).ToDictionary(x => x.Package, x => x.Uid);

    // A month of traffic: video on Wi-Fi leads, and the fictional sideloaded app spends mobile data
    // in the background, where nobody sees it.
    public Task<DataUsage> GetDataUsageAsync(string serial, DateTimeOffset since, CancellationToken ct = default)
    {
        const long mb = 1024 * 1024;
        var uids = DemoUids();
        UidTraffic Use(string package, NetworkKind network, bool foreground, long megabytes) =>
            new(uids[package], network, foreground, megabytes * mb);

        List<UidTraffic> traffic =
        [
            Use("com.netflix.mediaclient", NetworkKind.Wifi, true, 18_400),
            Use("com.netflix.mediaclient", NetworkKind.Mobile, true, 950),
            Use("com.facebook.katana", NetworkKind.Wifi, true, 2_300),
            Use("com.facebook.katana", NetworkKind.Mobile, true, 1_150),
            Use("com.facebook.katana", NetworkKind.Mobile, false, 420),
            Use(SideloadedDemoApp, NetworkKind.Mobile, false, 1_380),
            Use(SideloadedDemoApp, NetworkKind.Wifi, false, 610),
            Use("com.whatsapp", NetworkKind.Mobile, true, 640),
            Use("com.whatsapp", NetworkKind.Wifi, true, 1_900),
            Use("com.android.chrome", NetworkKind.Wifi, true, 1_250),
            Use("com.android.chrome", NetworkKind.Mobile, true, 310),
            new(1000, NetworkKind.Wifi, false, 540 * mb),
            new(DataUsage.TetheringUid, NetworkKind.Mobile, false, 720 * mb)
        ];
        return Task.FromResult(new DataUsage(since, traffic)
        {
            PackagesByUid = uids.ToDictionary(kv => kv.Value, kv => (IReadOnlyList<string>)[kv.Key]),
            BackgroundRestricted = _backgroundRestricted.Select(p => uids[p]).ToHashSet()
        });
    }

    public Task SetBackgroundDataRestrictedAsync(string serial, string packageName, bool restricted, CancellationToken ct = default)
    {
        if (restricted)
            _backgroundRestricted.Add(packageName);
        else
            _backgroundRestricted.Remove(packageName);
        return Task.CompletedTask;
    }

    // Benign real apps hold what they plausibly would; only the fictional sideloaded app holds
    // the set malware collects.
    private readonly Dictionary<(string Package, SpecialAccessKind Kind), string> _appOps = new()
    {
        [("com.facebook.katana", SpecialAccessKind.DisplayOverApps)] = "allow",
        [("com.microsoft.skydrive", SpecialAccessKind.AllFilesAccess)] = "allow",
        [(SideloadedDemoApp, SpecialAccessKind.DisplayOverApps)] = "allow",
        [(SideloadedDemoApp, SpecialAccessKind.InstallApps)] = "allow",
        [(SideloadedDemoApp, SpecialAccessKind.UsageAccess)] = "allow"
    };

    public Task<IReadOnlyList<SpecialAccessGrant>> GetSpecialAccessAsync(
        string serial, IReadOnlyCollection<string> packages, CancellationToken ct = default)
    {
        var grants = new List<SpecialAccessGrant>
        {
            new(SideloadedDemoApp, SpecialAccessKind.Accessibility),
            new(SideloadedDemoApp, SpecialAccessKind.NotificationAccess)
        };
        grants.AddRange(_appOps
            .Where(kv => kv.Value == "allow")
            .Select(kv => new SpecialAccessGrant(kv.Key.Package, kv.Key.Kind)
            {
                AppOp = SpecialAccessKinds.AppOps[kv.Key.Kind].AppOp,
                Mode = "allow",
                LastUsed = TimeSpan.FromMinutes(StableHash(kv.Key.Package + kv.Key.Kind) % 3000)
            }));
        return Task.FromResult<IReadOnlyList<SpecialAccessGrant>>(grants.Where(g => packages.Contains(g.PackageName)).ToList());
    }

    public Task SetAppOpAsync(string serial, string packageName, string appOp, string mode, bool forUid, CancellationToken ct = default)
    {
        var kind = SpecialAccessKinds.AppOps.First(kv => kv.Value.AppOp == appOp).Key;
        _appOps[(packageName, kind)] = mode;
        return Task.CompletedTask;
    }

    private readonly Dictionary<string, string[]> _bootReceivers = new(StringComparer.Ordinal)
    {
        ["com.whatsapp"] = ["com.whatsapp/.BootReceiver"],
        ["com.spotify.music"] = ["com.spotify.music/.BootReceiver"],
        ["com.microsoft.skydrive"] = ["com.microsoft.skydrive/.upload.BootReceiver"],
        [SideloadedDemoApp] = [$"{SideloadedDemoApp}/.StartReceiver", $"{SideloadedDemoApp}/.KeepAliveReceiver"],
        ["com.google.android.gms"] = ["com.google.android.gms/.chimera.GmsIntentOperationService$BootReceiver"]
    };
    private readonly HashSet<string> _disabledComponents = new(StringComparer.Ordinal);

    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetBootReceiversAsync(string serial, CancellationToken ct = default)
    {
        IReadOnlyDictionary<string, IReadOnlyList<string>> enabled = _bootReceivers
            .Select(kv => (kv.Key, Components: kv.Value.Where(c => !_disabledComponents.Contains(c)).ToList()))
            .Where(x => x.Components.Count > 0)
            .ToDictionary(x => x.Key, x => (IReadOnlyList<string>)x.Components, StringComparer.Ordinal);
        return Task.FromResult(enabled);
    }

    public Task SetComponentsEnabledAsync(string serial, IReadOnlyList<string> components, bool enabled, CancellationToken ct = default)
    {
        foreach (var component in components)
            if (enabled)
                _disabledComponents.Remove(component);
            else
                _disabledComponents.Add(component);
        return Task.CompletedTask;
    }

    public Task OpenSettingsAsync(string serial, string intentAction, CancellationToken ct = default) => Task.CompletedTask;

    public Task OpenAppSettingsAsync(string serial, string packageName, CancellationToken ct = default) => Task.CompletedTask;

    // A day off the charger: the screen leads, and the fictional sideloaded app keeps the phone awake.
    private readonly HashSet<string> _stopped = new(StringComparer.Ordinal);

    // An 8 GB phone: the fictional sideloaded app keeps a service running, video and chat sit in the cache.
    public Task<MemoryUse> GetMemoryUseAsync(string serial, CancellationToken ct = default)
    {
        const long mb = 1024 * 1024;
        var pid = 4000;
        ProcessMemory P(string name, long megabytes, ProcessState state) => new(name, pid++, megabytes * mb, state);

        List<ProcessMemory> processes =
        [
            P("surfaceflinger", 60, ProcessState.Native),
            P("system", 420, ProcessState.System),
            P("com.android.systemui", 310, ProcessState.Persistent),
            P("com.android.phone", 95, ProcessState.Persistent),
            P("com.google.android.googlequicksearchbox", 240, ProcessState.Home),
            P("com.facebook.katana", 380, ProcessState.Foreground),
            P("com.whatsapp", 210, ProcessState.Service),
            P(SideloadedDemoApp, 185, ProcessState.Service),
            P(SideloadedDemoApp + ":push", 60, ProcessState.Perceptible),
            P("com.spotify.music", 170, ProcessState.Perceptible),
            P("com.android.chrome", 290, ProcessState.Previous),
            P("com.netflix.mediaclient", 260, ProcessState.Cached),
            P("com.android.vending", 140, ProcessState.Cached),
            P("com.microsoft.skydrive", 90, ProcessState.Cached),
        ];
        processes.RemoveAll(p => _stopped.Contains(p.Name.Split(':')[0]));
        var cached = processes.Where(p => p.State == ProcessState.Cached).Sum(p => p.Bytes);
        return Task.FromResult(new MemoryUse(8L * 1024 * mb, 3_300 * mb + cached, processes) { CachedBytes = cached });
    }

    // Most apps were used today; a handful were left alone for weeks or years.
    public Task<AppActivity> GetAppActivityAsync(string serial, CancellationToken ct = default)
    {
        var idleDays = new Dictionary<string, double>
        {
            ["com.facebook.appmanager"] = 900,
            ["com.microsoft.skydrive"] = 143,
            ["com.google.android.apps.tachyon"] = 96,
            ["com.spotify.music"] = 47,
            ["com.miui.msa.global"] = 12,
        };
        var sinceLastUse = Seed.ToDictionary(s => s.Package,
            s => (TimeSpan?)TimeSpan.FromDays(idleDays.GetValueOrDefault(s.Package, 0.2)), StringComparer.Ordinal);
        // An app installed and never opened since.
        sinceLastUse["com.netflix.partner.activation"] = null;
        return Task.FromResult(new AppActivity(sinceLastUse)
        {
            Launchable = Seed.Select(s => s.Package).ToHashSet(StringComparer.Ordinal),
            FirstInstalled = Seed.ToDictionary(s => s.Package,
                s => s.Type == AppType.System ? new DateTime(2023, 10, 4) : new DateTime(2025, 2, 17), StringComparer.Ordinal)
        });
    }

    public Task<BatteryUsage> GetBatteryUsageAsync(string serial, CancellationToken ct = default)
    {
        var uids = DemoUids();
        PowerConsumer App(string package, double mah, params (string Key, double Value)[] parts) =>
            new($"Uid {uids[package]}", uids[package], mah, parts.ToDictionary(p => p.Key, p => p.Value));
        PowerConsumer Hardware(string name, double mah) => new(name, null, mah, new Dictionary<string, double>());

        return Task.FromResult(new BatteryUsage
        {
            OnBattery = new TimeSpan(14, 22, 0),
            ScreenOffOnBattery = new TimeSpan(11, 5, 0),
            CapacityMah = 4355,
            ComputedDrainMah = 2140,
            Consumers =
            [
                Hardware("Screen", 640),
                App(SideloadedDemoApp, 318, ("cpu", 64), ("wake", 201), ("gps", 53)),
                App("com.facebook.katana", 266, ("cpu", 182), ("wake", 31), ("wifi", 53)),
                Hardware("Cell standby", 174),
                App("com.whatsapp", 131, ("cpu", 88), ("wifi", 43)),
                App("com.android.chrome", 117, ("cpu", 97), ("wifi", 20)),
                new PowerConsumer("Uid 1000", 1000, 104, new Dictionary<string, double> { ["cpu"] = 104 }),
                Hardware("Idle", 92),
                App("com.netflix.mediaclient", 84, ("cpu", 31), ("video", 53)),
                Hardware("Wifi", 61),
                App("com.google.android.apps.tachyon", 12, ("cpu", 12))
            ],
            PackagesByUid = uids.ToDictionary(kv => kv.Value, kv => (IReadOnlyList<string>)[kv.Key]),
            UserDozeExemptions = new HashSet<string> { SideloadedDemoApp }
        });
    }

    public Task<CleanupReport> GetCleanupReportAsync(string serial, CancellationToken ct = default)
    {
        const long mb = 1024 * 1024;
        var now = DateTimeOffset.Now;
        FolderUsage[] folders =
        [
            new("/sdcard/DCIM", 4200 * mb), new("/sdcard/Android", 3400 * mb), new("/sdcard/Movies", 1900 * mb),
            new("/sdcard/WhatsApp", 1450 * mb), new("/sdcard/Download", 710 * mb), new("/sdcard/Music", 610 * mb),
            new("/sdcard/Pictures", 240 * mb),
            new("/sdcard/Documents", 35 * mb)
        ];
        CleanupCandidate[] candidates =
        [
            new("/sdcard/Movies/holiday-2025.mp4", 1210 * mb, now.AddMonths(-14), CleanupKind.LargeFile),
            new("/sdcard/backup-2026-12.zip", 700 * mb, now.AddDays(-12), CleanupKind.LargeFile),
            new("/sdcard/DCIM/.thumbnails", 312 * mb, null, CleanupKind.ThumbnailCache, IsDirectory: true),
            new("/sdcard/Movies/screen-recording.mp4", 186 * mb, now.AddDays(-40), CleanupKind.LargeFile),
            new("/sdcard/Download/notes-app.apk", 58 * mb, now.AddMonths(-7), CleanupKind.Installer,
                ApkPackage: "com.example.notes", ApkInstalled: false),
            new("/sdcard/Download/battery-saver-pro.apk", 12 * mb, now.AddMonths(-2), CleanupKind.Installer,
                ApkPackage: SideloadedDemoApp, ApkInstalled: true)
        ];
        return Task.FromResult(new CleanupReport(folders, candidates.Where(c => !_deletedFiles.Contains(c.Path)).ToList()));
    }

    public Task DeleteAsync(string serial, string remotePath, bool isDirectory, CancellationToken ct = default)
    {
        _deletedFiles.Add(remotePath);
        return Task.CompletedTask;
    }

    private static readonly Dictionary<string, (string Name, bool IsDir, long? Size)[]> FakeTree = new(StringComparer.Ordinal)
    {
        ["/sdcard"] =
        [
            ("DCIM", true, null), ("Download", true, null), ("Pictures", true, null),
            ("Music", true, null), ("Movies", true, null), ("Documents", true, null),
            ("Android", true, null), ("WhatsApp", true, null),
            ("backup-2026-12.zip", false, 734003200), ("notes.txt", false, 2048),
        ],
        ["/sdcard/DCIM"] = [("Camera", true, null), (".thumbnails", true, null)],
        ["/sdcard/DCIM/Camera"] =
        [
            ("IMG_20261210_091512.jpg", false, 4823000),
            ("IMG_20261210_091530.jpg", false, 5102400),
            ("IMG_20261210_134501.jpg", false, 3984512),
            ("IMG_20261209_201233.jpg", false, 4502300),
            ("IMG_20261208_152210.jpg", false, 5231002),
            ("IMG_20261207_084455.jpg", false, 4110233),
            ("IMG_20261205_173012.jpg", false, 6021004),
            ("IMG_20261203_091500.jpg", false, 3772120),
            ("IMG_20261201_221845.jpg", false, 4890012),
            ("VID_20261209_183000.mp4", false, 148006400),
        ],
        ["/sdcard/Download"] =
        [
            ("invoice.pdf", false, 182400), ("song.mp3", false, 7340032), ("app-release.apk", false, 56623104),
        ],
        ["/sdcard/Pictures"] = [("Screenshots", true, null), ("wallpaper.png", false, 3145728)],
    };

    private Task Set(string packageName, AppState state)
    {
        if (_states.ContainsKey(packageName))
            _states[packageName] = state;
        return Task.CompletedTask;
    }

    private const string SideloadedDemoApp = "com.fastboost.batterysaver";

    private static readonly (string Package, string Label, AppType Type, AppState State)[] Seed =
    [
        ("com.facebook.katana", "Facebook", AppType.User, AppState.Enabled),
        ("com.facebook.appmanager", "App Manager", AppType.System, AppState.Enabled),
        ("com.netflix.mediaclient", "Netflix", AppType.User, AppState.Enabled),
        ("com.netflix.partner.activation", "Netflix Activation", AppType.System, AppState.Enabled),
        ("com.microsoft.skydrive", "OneDrive", AppType.User, AppState.Enabled),
        ("com.microsoft.office.officehubrow", "Microsoft 365", AppType.User, AppState.Disabled),
        ("com.google.android.apps.tachyon", "Google Meet", AppType.System, AppState.Enabled),
        ("com.google.android.googlequicksearchbox", "Google", AppType.System, AppState.Enabled),
        ("com.android.chrome", "Chrome", AppType.System, AppState.Enabled),
        ("com.spotify.music", "Spotify", AppType.User, AppState.Enabled),
        ("com.whatsapp", "WhatsApp", AppType.User, AppState.Enabled),
        ("com.samsung.android.bixby.agent", "Bixby", AppType.System, AppState.UninstalledForUser),
        ("com.miui.analytics", "MIUI Analytics", AppType.System, AppState.Enabled),
        ("com.miui.msa.global", "MIUI System Ads", AppType.System, AppState.Enabled),
        ("com.android.vending", "Play Store", AppType.System, AppState.Enabled),
        ("com.android.systemui", "System UI", AppType.System, AppState.Enabled),
        ("com.android.settings", "Settings", AppType.System, AppState.Enabled),
        ("com.android.phone", "Phone", AppType.System, AppState.Enabled),
        // Fictional, so the security review has something to show without casting a real app as malware.
        (SideloadedDemoApp, "Battery Saver Pro", AppType.User, AppState.Enabled),
    ];
}
