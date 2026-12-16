using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views.Tabs;

public partial class PhotosView : UserControl
{
    public PhotosView() => InitializeComponent();

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private async void PhotoPullButton_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && await this.PickFolderAsync("Save to folder") is { } folder)
            await vm.Photos.SaveSelectedToAsync(folder);
    }

    private void PhotoGrid_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm && sender is ListBox list)
            vm.Photos.SetSelection(list.SelectedItems?.OfType<PhotoItemViewModel>() ?? []);
    }

    private void PhotoGrid_DoubleTapped(object? sender, TappedEventArgs e) =>
        Vm?.Photos.OpenPreviewCommand.Execute(null);
}
