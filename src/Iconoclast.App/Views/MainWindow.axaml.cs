using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        AddHandler(KeyDownEvent, PreviewKeys, RoutingStrategies.Tunnel);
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

        vm.PrepareInstall(items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList());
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
}
