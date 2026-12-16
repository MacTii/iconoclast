using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views.Tabs;

public partial class FilesView : UserControl
{
    public FilesView() => InitializeComponent();

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private async void PullButton_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
            return;
        if (vm.Files.SelectedEntry is not { IsDirectory: false } file)
        {
            vm.Files.Status = "Select a file first.";
            return;
        }
        if (await this.PickFolderAsync("Save to folder") is { } folder)
            await vm.Files.PullToAsync(file, folder);
    }

    private async void PushButton_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && await this.PickFileAsync("Upload a file to the phone") is { } path)
            await vm.Files.PushFromAsync(path);
    }

    private void FilesList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Vm is { } vm && vm.Files.OpenCommand.CanExecute(null))
            vm.Files.OpenCommand.Execute(null);
    }
}
