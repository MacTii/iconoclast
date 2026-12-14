namespace Iconoclast.Infrastructure.Adb;

// Finds the scrcpy executable the same way AdbLocator finds adb: a bundled copy under
// tools/scrcpy wins (known version), then an env override, then PATH. scrcpy is optional —
// Locate returns null when it is not present, and the caller surfaces a friendly message.
internal static class ScrcpyLocator
{
    private const string EnvVar = "ICONOCLAST_SCRCPY";

    public static string? Locate()
    {
        var exe = OperatingSystem.IsWindows() ? "scrcpy.exe" : "scrcpy";

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "scrcpy", exe);
            if (File.Exists(candidate))
                return candidate;
        }

        var fromEnv = Environment.GetEnvironmentVariable(EnvVar);
        if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(fromEnv))
            return fromEnv;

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
