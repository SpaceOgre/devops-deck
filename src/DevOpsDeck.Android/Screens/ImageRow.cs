using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>An image of the comment that is being written: a small picture, its name, what becomes of it, and a cross that takes it out.</summary>
internal sealed class ImageRow : Border
{
    private readonly Image _picture = new() { Stretch = Stretch.UniformToFill };

    /// <param name="image">The image.</param>
    /// <param name="remove">What the cross does; null while the comment is on its way.</param>
    internal ImageRow(CommentImage image, Action? remove)
    {
        var frame = new Border
        {
            Width = Sizes.Picture,
            Height = Sizes.Picture,
            CornerRadius = new CornerRadius(Sizes.SmallRadius),
            ClipToBounds = true,
            Child = _picture,
            VerticalAlignment = VerticalAlignment.Center,
        }.Token(BackgroundProperty, "Surface.Panel");
        var line = Ui.Small(image.Line, image.HasFailed ? "Status.Failed.Foreground" : "Text.Muted");
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        var words = Ui.Column(2, Ui.Text(image.Name), line);
        words.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = Sizes.IconGap };
        grid.Children.Add(frame);
        grid.Children.Add(words.At(column: 1));
        if (remove is not null)
        {
            grid.Children.Add(Ui.Flat(Ui.Icon("Icon.Close", colour: "Text.Secondary"), remove, image.RemoveName).At(column: 2));
        }

        Child = grid;
        Padding = new Thickness(Sizes.Gap);
        CornerRadius = new CornerRadius(Sizes.Radius);
        BorderThickness = new Thickness(1);
        this.Token(BackgroundProperty, "Surface.Raised").Token(BorderBrushProperty, "Border.Default");
        if (image.Content is { } content)
        {
            _ = ShowAsync(content);
        }
    }

    private async Task ShowAsync(ReadOnlyMemory<byte> content)
    {
        try
        {
            // Twice as wide as it is shown, for a screen with small points and a picture that is higher than wide.
            _picture.Source = await Task.Run(() => Bitmap.DecodeToWidth(new MemoryStream(content.ToArray(), writable: false), (int)Sizes.Picture * 4));
        }
#pragma warning disable CA1031 // The row says all that matters without its picture.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }
}
