using Avalonia.Controls;
using Avalonia.Interactivity;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views.Tabs;

public partial class AppsView : UserControl
{
    // A selection is a short list of names; anything far bigger is not one of ours.
    private const long MaxSelectionFileBytes = 1024 * 1024;

    public AppsView() => InitializeComponent();

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private async void InstallApk_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
            return;
        var paths = await this.PickFilesAsync("Install APK (select the base APK and any splits)", FileDialogs.Apk);
        if (paths.Count > 0)
            vm.PrepareInstall(paths);
    }

    private async void BackupApk_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && await this.PickFolderAsync("Back up APKs to folder") is { } folder)
            await vm.BackupApksToAsync(folder);
    }

    private async void ExportSelection_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || vm.ExportSelection() is not { } json)
            return;
        if (await this.PickSaveFileAsync("Export selection", "iconoclast-selection.json", FileDialogs.Selection) is not { } path)
            return;

        await File.WriteAllTextAsync(path, json);
        vm.StatusMessage = $"Selection saved to {path}.";
    }

    private async void ImportSelection_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || await this.PickFileAsync("Import selection", FileDialogs.Selection) is not { } path)
            return;

        if (new FileInfo(path).Length > MaxSelectionFileBytes)
        {
            vm.StatusMessage = "This file is too large to be a selection file.";
            return;
        }
        vm.ImportSelection(await File.ReadAllTextAsync(path));
    }

    // The grid virtualizes rows, so this fires only for rows scrolled into view: the moment to
    // fetch that app's real icon, instead of all of them up front.
    private void AppsGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (Vm is { } vm && e.Row.DataContext is AppRowViewModel row)
            vm.RequestAppAppearance(row);
    }
}
