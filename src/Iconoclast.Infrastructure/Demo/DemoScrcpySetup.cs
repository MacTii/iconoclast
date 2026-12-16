using Iconoclast.Application.Abstractions;

namespace Iconoclast.Infrastructure.Demo;

internal sealed class DemoScrcpySetup : IScrcpySetup
{
    public bool IsAvailable => true;
    public bool CanDownload => true;
    public string Version => "5.1";
    public bool NeedsUpdate => false;
    public Task InstallAsync(IProgress<double>? progress = null, CancellationToken ct = default) => Task.CompletedTask;
}
