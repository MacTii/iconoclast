using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, Window_DragOver);
        AddHandler(DragDrop.DropEvent, Window_Drop);
    }

    // Only files and folders are accepted (folders for what Back up APK… saved); which of them
    // are installable APKs is decided on drop, where the reason can be shown.
    private static void Window_DragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;

    private void Window_Drop(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || e.DataTransfer.TryGetFiles() is not { } items)
            return;

        var paths = items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList();
        Tabs.SelectedItem = AppsTab;
        vm.PrepareInstall(paths);
    }

    private static readonly FilePickerFileType ApkFileType = new("Android app (APK)") { Patterns = ["*.apk"] };

    private async void InstallApk_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Install APK (select the base APK and any splits)",
            AllowMultiple = true,
            FileTypeFilter = [ApkFileType]
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0)
            vm.PrepareInstall(paths);
    }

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

    private async void BackupApk_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Back up APKs to folder",
            AllowMultiple = false
        });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } localDir)
            return;

        await vm.BackupApksToAsync(localDir);
    }

    private static readonly FilePickerFileType SelectionFileType = new("Iconoclast selection") { Patterns = ["*.json"] };

    private async void ExportSelection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || vm.ExportSelection() is not { } json)
            return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export selection",
            SuggestedFileName = "iconoclast-selection.json",
            DefaultExtension = "json",
            FileTypeChoices = [SelectionFileType]
        });
        if (file?.TryGetLocalPath() is not { } path)
            return;

        await File.WriteAllTextAsync(path, json);
        vm.StatusMessage = $"Selection saved to {path}.";
    }

    private async void ImportSelection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import selection",
            AllowMultiple = false,
            FileTypeFilter = [SelectionFileType]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
            return;

        // A selection is a short list of names; anything far bigger is not one of ours.
        if (new FileInfo(path).Length > 1024 * 1024)
        {
            vm.StatusMessage = "This file is too large to be a selection file.";
            return;
        }
        vm.ImportSelection(await File.ReadAllTextAsync(path));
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
