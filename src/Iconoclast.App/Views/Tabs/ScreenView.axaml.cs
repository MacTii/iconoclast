using Avalonia.Controls;
using Avalonia.Interactivity;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views.Tabs;

public partial class ScreenView : UserControl
{
    public ScreenView() => InitializeComponent();

    private async void ScreenSaveButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && await this.PickFolderAsync("Save screenshot to folder") is { } folder)
            await vm.Screen.SaveScreenshotToAsync(folder);
    }
}
