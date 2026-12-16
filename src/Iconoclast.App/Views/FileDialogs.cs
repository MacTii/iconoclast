using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Iconoclast.App.Views;

// Each returns a local path, or null (an empty list) when the user cancels.
internal static class FileDialogs
{
    public static readonly FilePickerFileType Apk = new("Android app (APK)") { Patterns = ["*.apk"] };
    public static readonly FilePickerFileType Selection = new("Iconoclast selection") { Patterns = ["*.json"] };
    public static readonly FilePickerFileType VCard = new("Contacts (vCard)") { Patterns = ["*.vcf"] };
    public static readonly FilePickerFileType Csv = new("Spreadsheet (CSV)") { Patterns = ["*.csv"] };

    public static async Task<string?> PickFolderAsync(this Visual view, string title)
    {
        var folders = await Storage(view).OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> PickFileAsync(this Visual view, string title, FilePickerFileType? type = null) =>
        (await PickFilesAsync(view, title, type, allowMultiple: false)).FirstOrDefault();

    public static async Task<IReadOnlyList<string>> PickFilesAsync(this Visual view, string title,
        FilePickerFileType? type = null, bool allowMultiple = true)
    {
        var files = await Storage(view).OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = allowMultiple,
            FileTypeFilter = type is null ? null : [type]
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public static async Task<string?> PickSaveFileAsync(this Visual view, string title, string suggestedName, FilePickerFileType type)
    {
        var file = await Storage(view).SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = Path.GetExtension(suggestedName).TrimStart('.'),
            FileTypeChoices = [type]
        });
        return file?.TryGetLocalPath();
    }

    private static IStorageProvider Storage(Visual view) => TopLevel.GetTopLevel(view)!.StorageProvider;
}
