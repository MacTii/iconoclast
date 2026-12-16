using Avalonia.Controls;
using Avalonia.Input;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views.Tabs;

public partial class ConsoleView : UserControl
{
    public ConsoleView() => InitializeComponent();

    private void ConsoleInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainWindowViewModel vm && vm.Console.RunCommand.CanExecute(null))
            vm.Console.RunCommand.Execute(null);
    }
}
