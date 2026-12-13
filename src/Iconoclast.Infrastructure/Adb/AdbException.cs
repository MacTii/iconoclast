namespace Iconoclast.Infrastructure.Adb;

public sealed class AdbException : Exception
{
    public AdbException(string message) : base(message) { }
    public AdbException(string message, Exception inner) : base(message, inner) { }
}

public sealed class AdbNotFoundException : Exception
{
    public AdbNotFoundException()
        : base("adb not found. Place adb.exe in the tools/adb folder next to the app, "
             + "set the ICONOCLAST_ADB variable, or add adb to PATH.")
    {
    }
}
