namespace Iconoclast.Infrastructure.Adb;

internal static class AdbLocator
{
    private const string EnvVar = "ICONOCLAST_ADB";

    // Where the app puts adb when the user downloads it from Google (see PlatformToolsInstaller).
    public static string DownloadedDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Iconoclast", "platform-tools");

    public static string? Locate()
    {
        var exe = OperatingSystem.IsWindows() ? "adb.exe" : "adb";

        // 1) adb bundled with the app — preferred, because it guarantees a known version
        var bundled = Path.Combine(AppContext.BaseDirectory, "tools", "adb", exe);
        if (File.Exists(bundled))
            return bundled;

        // 2) a repo-level tools/adb when running from source (bin/<cfg>/<tfm> is several levels deep)
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "adb", exe);
            if (File.Exists(candidate))
                return candidate;
        }

        // 3) explicit override set by the user
        var fromEnv = Environment.GetEnvironmentVariable(EnvVar);
        if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(fromEnv))
            return fromEnv;

        // 4) adb the user downloaded through the app; before PATH, as it was asked for explicitly
        var downloaded = Path.Combine(DownloadedDirectory, exe);
        if (File.Exists(downloaded))
            return downloaded;

        // 5) adb from PATH
        var path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(path))
        {
            foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(dir.Trim(), exe);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }
}
