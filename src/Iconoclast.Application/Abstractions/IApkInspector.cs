using Iconoclast.Domain.Applications;

namespace Iconoclast.Application.Abstractions;

// Reads APK files on the PC, so the user sees what they are about to install.
public interface IApkInspector
{
    // Null when the file is not an APK that can be read.
    ApkInfo? Inspect(string localPath);
}
