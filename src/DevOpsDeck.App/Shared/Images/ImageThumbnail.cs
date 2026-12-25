using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>A small picture of an image on this computer, decoded off the UI thread; empty when it cannot be shown.</summary>
public sealed class ImageThumbnail : Image
{
    public static readonly StyledProperty<TextImage?> OfProperty =
        AvaloniaProperty.Register<ImageThumbnail, TextImage?>(nameof(Of));

    // Twice the size it is drawn at, for a scaled screen.
    private const int DecodedWidth = 104;

    protected override Type StyleKeyOverride => typeof(Image);

    public TextImage? Of
    {
        get => GetValue(OfProperty);
        set => SetValue(OfProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == OfProperty)
        {
            _ = ShowAsync(Of);
        }
    }

    private async Task ShowAsync(TextImage? image)
    {
        Source = null;
        if (image is null)
        {
            return;
        }

        try
        {
            var picture = await Task.Run(() =>
            {
                using var content = UprightPicture.Of(image);
                return Bitmap.DecodeToWidth(content, DecodedWidth);
            });
            if (ReferenceEquals(image, Of))
            {
                Source = picture;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Nothing to show: its name is beside it.
        }
    }
}
