namespace Iconoclast.Infrastructure.Adb;

// Finds scrcpy the way AdbLocator finds adb: a copy under tools/scrcpy next to the app, the one
// Iconoclast downloaded, an env override, then PATH. scrcpy is optional, so Locate returns null
// when it is nowhere and the Screen tab offers the download.
internal static class ScrcpyLocator
{
    private const string EnvVar = "ICONOCLAST_SCRCPY";

    public static string DownloadedDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Iconoclast", "scrcpy");

    public static string? Locate()
    {
        var exe = OperatingSystem.IsWindows() ? "scrcpy.exe" : "scrcpy";

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "scrcpy", exe);
            if (File.Exists(candidate))
                return candidate;
        }

        var downloaded = Path.Combine(DownloadedDirectory, exe);
        if (File.Exists(downloaded))
            return downloaded;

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
