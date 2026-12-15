using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Iconoclast.App.Converters;
using Iconoclast.Domain.Files;

namespace Iconoclast.App.ViewModels;

public sealed partial class PhotoItemViewModel : ObservableObject
{
    public PhotoItemViewModel(RemoteFileStat stat)
    {
        Stat = stat;
        File = new RemoteFile { Name = System.IO.Path.GetFileName(stat.Path), Path = stat.Path, SizeBytes = stat.Bytes };
    }

    public RemoteFileStat Stat { get; }
    public RemoteFile File { get; }
    public string Name => File.Name;
    public string Details =>
        $"{Stat.Modified.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)} · {FileSizeConverter.Format(Stat.Bytes)}";

    // Null until the real thumbnail is pulled from the device; the tile shows a colored
    // placeholder in the meantime (and permanently in demo mode, where no bytes transfer).
    [ObservableProperty] private Bitmap? _thumbnail;

    public bool IsVideo =>
        Name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ||
        Name.EndsWith(".mov", StringComparison.OrdinalIgnoreCase) ||
        Name.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase);

    public string Glyph => IsVideo ? "▶" : "\U0001F5BC"; // ▶ / 🖼

    public IBrush PlaceholderBrush => new SolidColorBrush(Palette[StableIndex(Name, Palette.Length)]);

    private static readonly Color[] Palette =
    [
        Color.Parse("#3A4A63"), Color.Parse("#4A3A63"), Color.Parse("#63463A"),
        Color.Parse("#3A6356"), Color.Parse("#5A633A"), Color.Parse("#633A4E")
    ];

    private static int StableIndex(string text, int modulo)
    {
        unchecked
        {
            var hash = 17;
            foreach (var c in text)
                hash = hash * 31 + c;
            return (hash & 0x7fffffff) % modulo;
        }
    }
}
