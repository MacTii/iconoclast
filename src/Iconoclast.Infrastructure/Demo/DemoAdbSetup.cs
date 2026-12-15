using Iconoclast.Application.Abstractions;

namespace Iconoclast.Infrastructure.Demo;

internal sealed class DemoAdbSetup : IAdbSetup
{
    public bool IsAdbAvailable => true;
    public string TermsUrl => "https://developer.android.com/tools/releases/platform-tools";
    public Task InstallAsync(IProgress<double>? progress = null, CancellationToken ct = default) => Task.CompletedTask;
}
