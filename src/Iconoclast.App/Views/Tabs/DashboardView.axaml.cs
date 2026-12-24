using Avalonia.Controls;
using Avalonia.Interactivity;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views.Tabs;

public partial class DashboardView : UserControl
{
    public DashboardView() => InitializeComponent();

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private async void StartBackup_Click(object? sender, RoutedEventArgs e)
    {
        BackupButton.Flyout?.Hide();
        if (Vm is { } vm && await this.PickFolderAsync("Choose where to keep phone backups") is { } root)
            await vm.StartBackupAsync(root);
    }

    private async void RestorePhotos_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && await this.PickFolderAsync("Choose a phone backup to copy photos from") is { } folder)
            await vm.RestorePhotosAsync(folder);
    }

    // Explorer opens the folder itself; the path is our own backup folder, never user-typed text.
    private void OpenBackupFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is { Backup.LastFolder: { } folder } && Directory.Exists(folder))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
    }
}
