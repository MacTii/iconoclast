using Iconoclast.App.ViewModels;
using Iconoclast.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Iconoclast.App.Composition;

// The only place that knows all layers at once (composition root).
internal static class ServiceConfiguration
{
    public static IServiceProvider Build(bool demo = false)
    {
        var services = new ServiceCollection();
        services.AddIconoclastInfrastructure(demo);
        services.AddSingleton<MainWindowViewModel>();
        return services.BuildServiceProvider();
    }
}
