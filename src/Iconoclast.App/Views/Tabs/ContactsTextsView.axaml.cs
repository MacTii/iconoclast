using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Iconoclast.App.ViewModels;

namespace Iconoclast.App.Views.Tabs;

public partial class ContactsTextsView : UserControl
{
    public ContactsTextsView() => InitializeComponent();

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private async void ImportVCard_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && await this.PickFileAsync("Import contacts from a vCard file", FileDialogs.VCard) is { } path)
            await vm.ImportVCardAsync(path);
    }

    private void ExportContacts_Click(object? sender, RoutedEventArgs e) =>
        Export("contacts", "contacts.vcf", FileDialogs.VCard, (vm, serial) => vm.Messages.ExportContactsAsync(serial));

    private void ExportTexts_Click(object? sender, RoutedEventArgs e) =>
        Export("texts", "texts.csv", FileDialogs.Csv, (vm, serial) => vm.Messages.ExportTextsAsync(serial));

    // The phone is read before the file is picked, so a phone that refuses access never leaves an empty file.
    private async void Export(string what, string fileName, FilePickerFileType type,
        Func<MainWindowViewModel, string, Task<string?>> read)
    {
        if (Vm is not { SelectedDevice: { } device } vm)
            return;

        try
        {
            if (await read(vm, device.Serial) is not { } content)
            {
                vm.StatusMessage = $"This phone does not let ADB read its {what}.";
                return;
            }
            if (await this.PickSaveFileAsync($"Export {what}", fileName, type) is not { } path)
                return;

            // With a BOM, Excel opens Polish and other non-ASCII text as UTF-8 instead of guessing.
            await File.WriteAllTextAsync(path, content, new UTF8Encoding(true));
            vm.StatusMessage = $"Saved {what} to {path}.";
        }
        catch (Exception ex)
        {
            vm.StatusMessage = $"Export failed: {ex.Message}";
        }
    }
}
