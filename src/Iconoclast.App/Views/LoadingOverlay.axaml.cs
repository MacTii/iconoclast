using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Iconoclast.App.Views;

public partial class LoadingOverlay : UserControl
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<LoadingOverlay, string>(nameof(Text), "Loading…");

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public LoadingOverlay() => AvaloniaXamlLoader.Load(this);
}
