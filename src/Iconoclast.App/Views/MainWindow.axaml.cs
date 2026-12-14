using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private async void PullButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;
        if (vm.Files.SelectedEntry is not { IsDirectory: false } file)
        {
            vm.Files.Status = "Select a file first.";
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Save to folder",
            AllowMultiple = false
        });

        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } localDir)
            return;

        await vm.Files.PullToAsync(file, localDir);
    }

    private void FilesList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.Files.OpenCommand.CanExecute(null))
            vm.Files.OpenCommand.Execute(null);
    }

    private void ConsoleInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        if (DataContext is MainWindowViewModel vm && vm.Console.RunCommand.CanExecute(null))
            vm.Console.RunCommand.Execute(null);
    }
}
