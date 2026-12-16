using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Iconoclast.App.Composition;
using Iconoclast.App.Settings;
using Iconoclast.App.ViewModels;
using Iconoclast.App.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Iconoclast.App;

public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var demo = desktop.Args?.Contains("--demo") == true;
            PhotosViewModel.ClearCache();
            desktop.Exit += (_, _) => PhotosViewModel.ClearCache();
            var services = ServiceConfiguration.Build(demo);
            var viewModel = services.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = viewModel };

            // Demo mode keeps the defaults, so README screenshots come out the same every time.
            if (!demo)
            {
                var settings = SettingsStore.Load(SettingsStore.DefaultPath);
                viewModel.ApplySettings(settings);
                window.ApplyPlacement(settings);
                void Save() => SettingsStore.Save(SettingsStore.DefaultPath, viewModel.CaptureSettings(window.CapturePlacement()));
                window.Closing += (_, _) => Save();
                viewModel.Wifi.EndpointsChanged = Save;
            }

            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
