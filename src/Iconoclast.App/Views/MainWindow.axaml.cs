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

    private async void PushButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Upload a file to the phone",
            AllowMultiple = false
        });

        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } localPath)
            return;

        await vm.Files.PushFromAsync(localPath);
    }

    private async void PhotoPullButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;
        if (vm.Photos.SelectedPhoto is not { } photo)
        {
            vm.Photos.Status = "Select a photo first.";
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Save photo to folder",
            AllowMultiple = false
        });

        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } localDir)
            return;

        await vm.Files.PullToAsync(photo.File, localDir);
        vm.Photos.Status = vm.Files.Status;
    }

    private async void ScreenSaveButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Save screenshot to folder",
            AllowMultiple = false
        });

        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } localDir)
            return;

        await vm.Screen.SaveScreenshotToAsync(localDir);
    }

    private void FilesList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.Files.OpenCommand.CanExecute(null))
            vm.Files.OpenCommand.Execute(null);
    }

    // The grid virtualizes rows, so this fires only for rows scrolled into view — the right
    // moment to fetch that app's real icon lazily instead of all of them up front.
    private void AppsGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && e.Row.DataContext is AppRowViewModel row)
            vm.RequestAppAppearance(row);
    }

    private void ConsoleInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        if (DataContext is MainWindowViewModel vm && vm.Console.RunCommand.CanExecute(null))
            vm.Console.RunCommand.Execute(null);
    }
}
