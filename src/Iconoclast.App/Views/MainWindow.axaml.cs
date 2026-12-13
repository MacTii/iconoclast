using Avalonia.Controls;
using Avalonia.Input;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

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
