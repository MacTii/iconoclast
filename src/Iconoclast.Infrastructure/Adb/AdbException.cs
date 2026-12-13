namespace Iconoclast.Infrastructure.Adb;

public sealed class AdbException : Exception
{
    public AdbException(string message) : base(message) { }
    public AdbException(string message, Exception inner) : base(message, inner) { }
}

public sealed class AdbNotFoundException : Exception
{
    public AdbNotFoundException()
        : base("Nie znaleziono adb. Umieść adb.exe w katalogu tools/adb obok aplikacji, "
             + "ustaw zmienną ICONOCLAST_ADB albo dodaj adb do PATH.")
    {
    }
}
