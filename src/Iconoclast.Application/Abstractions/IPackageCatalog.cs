using Iconoclast.Domain.Applications;

namespace Iconoclast.Application.Abstractions;

public interface IPackageCatalog
{
    bool TryGet(string packageName, out PackageInfo? info);
}

public sealed record PackageInfo(string PackageName, RiskLevel Risk, string? Description);
