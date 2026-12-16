using Iconoclast.Application.Abstractions;
using Iconoclast.Application.Ios;
using Iconoclast.Application.Services;
using Iconoclast.Infrastructure.Adb;
using Iconoclast.Infrastructure.Android;
using Iconoclast.Infrastructure.Catalog;
using Iconoclast.Infrastructure.Demo;
using Iconoclast.Infrastructure.Ios;
using Iconoclast.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Iconoclast.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddIconoclastInfrastructure(
        this IServiceCollection services, bool demo = false, string? databasePath = null)
    {
        databasePath ??= demo ? DemoDatabasePath() : DefaultDatabasePath();

        if (demo)
        {
            services.AddSingleton<IDeviceService, DemoDeviceService>();
            services.AddSingleton<IAdbSetup, DemoAdbSetup>();
            services.AddSingleton<IScrcpySetup, DemoScrcpySetup>();
            services.AddSingleton<IIosDeviceService, DemoIosDeviceService>();
        }
        else
        {
            services.AddSingleton<IAdb, AdvancedSharpAdb>();
            services.AddSingleton<IDeviceService, AndroidDeviceService>();
            services.AddSingleton<IAdbSetup, PlatformToolsInstaller>();
            services.AddSingleton<IScrcpySetup, ScrcpyInstaller>();
            services.AddSingleton<IIosDeviceService, PyMobileDeviceService>();
        }

        services.AddSingleton<IChangeLog>(_ => new SqliteChangeLog(databasePath));
        services.AddSingleton<IPackageCatalog, EmbeddedPackageCatalog>();
        // Reads files on the PC only, so demo mode uses the real one too.
        services.AddSingleton<IApkInspector, LocalApkInspector>();
        services.AddSingleton(sp => new DeviceManager(
            sp.GetRequiredService<IDeviceService>(), sp.GetRequiredService<IChangeLog>(),
            sp.GetRequiredService<IPackageCatalog>(), sp.GetRequiredService<IApkInspector>(),
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "removed-apps"),
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "deleted-files")));

        return services;
    }

    private static string DefaultDatabasePath()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDir, "Iconoclast", "iconoclast.db");
    }

    // A fresh history per demo run keeps the fictional phone's changes out of the real history
    // and makes README screenshots start from the same empty state every time.
    private static string DemoDatabasePath()
    {
        var root = Path.Combine(Path.GetTempPath(), "iconoclast-demo");
        // One folder per process, so a second demo window never deletes the database the first has open.
        if (Directory.Exists(root))
        {
            foreach (var stale in Directory.GetDirectories(root))
            {
                try { Directory.Delete(stale, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return Path.Combine(root, Environment.ProcessId.ToString(), "iconoclast.db");
    }
}
