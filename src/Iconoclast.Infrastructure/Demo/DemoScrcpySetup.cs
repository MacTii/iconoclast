using Iconoclast.Application.Abstractions;

namespace Iconoclast.Infrastructure.Demo;

internal sealed class DemoScrcpySetup : IScrcpySetup
{
    public bool IsAvailable => true;
    public bool CanDownload => true;
    public Task InstallAsync(IProgress<double>? progress = null, CancellationToken ct = default) => Task.CompletedTask;
}
