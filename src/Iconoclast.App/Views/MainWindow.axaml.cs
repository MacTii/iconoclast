using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Iconoclast.App.Settings;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, Window_DragOver);
        AddHandler(DragDrop.DropEvent, Window_Drop);
        AddHandler(KeyDownEvent, PreviewKeys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private UserSettings _placement = new();

    // Called before the window is shown. A saved position is used only if it still lands on a
    // connected screen, so unplugging a monitor cannot open the window out of sight.
    public void ApplyPlacement(UserSettings settings)
    {
        _placement = settings;
        if (settings is { Width: > 0, Height: > 0 })
        {
            Width = Math.Max(settings.Width.Value, MinWidth);
            Height = Math.Max(settings.Height.Value, MinHeight);
        }
        if (settings is { X: { } x, Y: { } y } && Screens.All.Any(s => s.WorkingArea.Contains(new PixelPoint(x + 50, y + 50))))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(x, y);
        }
        if (settings.Maximized)
            WindowState = WindowState.Maximized;
    }

    // A maximized window keeps the normal placement it was loaded with, so un-maximizing on the
    // next run returns to the size the user last chose.
    public UserSettings CapturePlacement() => WindowState == WindowState.Normal
        ? _placement with { Width = Width, Height = Height, X = Position.X, Y = Position.Y, Maximized = false }
        : _placement with { Maximized = WindowState == WindowState.Maximized };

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

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Save to folder",
            AllowMultiple = false
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } localDir)
            await vm.Photos.SaveSelectedToAsync(localDir);
    }

    private void PhotoGrid_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && sender is ListBox list)
            vm.Photos.SetSelection(list.SelectedItems?.OfType<PhotoItemViewModel>() ?? []);
    }

    private void PhotoGrid_DoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.Photos.OpenPreviewCommand.Execute(null);
    }

    // Tunnelling, so the preview gets the arrow keys before the photo grid underneath (which
    // would otherwise use them to move its selection).
    private void PreviewKeys(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel { Photos.IsPreviewOpen: true } vm)
            return;
        switch (e.Key)
        {
            case Key.Left: vm.Photos.PreviousCommand.Execute(null); e.Handled = true; break;
            case Key.Right: vm.Photos.NextCommand.Execute(null); e.Handled = true; break;
            case Key.Escape: vm.Photos.ClosePreviewCommand.Execute(null); e.Handled = true; break;
        }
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

    private static readonly FilePickerFileType VCardFileType = new("Contacts (vCard)") { Patterns = ["*.vcf"] };
    private static readonly FilePickerFileType CsvFileType = new("Spreadsheet (CSV)") { Patterns = ["*.csv"] };

    private async void ImportVCard_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import contacts from a vCard file",
            AllowMultiple = false,
            FileTypeFilter = [VCardFileType]
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            await vm.ImportVCardAsync(path);
    }

    private void ExportContacts_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ExportMessagesData("contacts", "contacts.vcf", VCardFileType, (vm, serial) => vm.Messages.ExportContactsAsync(serial));

    private void ExportTexts_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        ExportMessagesData("texts", "texts.csv", CsvFileType, (vm, serial) => vm.Messages.ExportTextsAsync(serial));

    // The phone is read before the file is picked, so a phone that refuses access never leaves an empty file.
    private async void ExportMessagesData(string what, string fileName, FilePickerFileType type,
        Func<MainWindowViewModel, string, Task<string?>> read)
    {
        if (DataContext is not MainWindowViewModel { SelectedDevice: { } device } vm)
            return;

        try
        {
            if (await read(vm, device.Serial) is not { } content)
            {
                vm.StatusMessage = $"This phone does not let ADB read its {what}.";
                return;
            }

            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = $"Export {what}",
                SuggestedFileName = fileName,
                DefaultExtension = type.Patterns![0][2..],
                FileTypeChoices = [type]
            });
            if (file?.TryGetLocalPath() is not { } path)
                return;

            // With a BOM, Excel opens Polish and other non-ASCII text as UTF-8 instead of guessing.
            await File.WriteAllTextAsync(path, content, new System.Text.UTF8Encoding(true));
            vm.StatusMessage = $"Saved {what} to {path}.";
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"Export failed: {ex.Message}";
        }
    }

    private async void StartBackup_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        BackupButton.Flyout?.Hide();
        if (DataContext is not MainWindowViewModel vm)
            return;

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose where to keep phone backups"
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } root)
            await vm.StartBackupAsync(root);
    }

    // Explorer opens the folder itself; the path is our own backup folder, never user-typed text.
    private void OpenBackupFolder_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { Backup.LastFolder: { } folder } && Directory.Exists(folder))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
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
