namespace Iconoclast.Domain.Applications;

// What an APK file on the PC says about itself, read before it is installed.
// SplitName is set for a split APK (e.g. "config.xhdpi"), which cannot be installed on its own.
public sealed record ApkInfo(string PackageName, string? VersionName, string? Label, string? SplitName)
{
    public bool IsSplit => SplitName is not null;
}
