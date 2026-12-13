namespace Iconoclast.Infrastructure.Adb;

internal static class AdbLocator
{
    private const string EnvVar = "ICONOCLAST_ADB";

    public static string? Locate()
    {
        var exe = OperatingSystem.IsWindows() ? "adb.exe" : "adb";

        // 1) adb bundled with the app — preferred, because it guarantees a known version
        var bundled = Path.Combine(AppContext.BaseDirectory, "tools", "adb", exe);
        if (File.Exists(bundled))
            return bundled;

        // 2) explicit override set by the user
        var fromEnv = Environment.GetEnvironmentVariable(EnvVar);
        if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(fromEnv))
            return fromEnv;

        // 3) adb z PATH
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
