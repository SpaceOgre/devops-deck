using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.PhoneUi.Controls;

/// <summary>A person's initials in a circle, and their picture over them when there is one. A name always stands beside it.</summary>
internal sealed class Avatar : Border
{
    private static readonly ConditionalWeakTable<byte[], Bitmap> _decoded = [];

    private readonly PersonKey _person;
    private readonly PersonPictures? _pictures;
    private readonly PicturesOnce? _once;
    private bool _hasPicture;

    /// <param name="person">Who it is.</param>
    /// <param name="pictures">Where the picture is from; null for the initials alone.</param>
    /// <param name="once">For a list that is drawn again and again: what it asked for already.</param>
    internal Avatar(PersonKey person, PersonPictures? pictures, PicturesOnce? once = null)
    {
        _once = once;
        _person = person;
        _pictures = pictures;
        Width = Height = Sizes.Avatar;
        CornerRadius = new CornerRadius(Sizes.Avatar / 2);
        ClipToBounds = true;
        VerticalAlignment = VerticalAlignment.Center;
        this.Token(BackgroundProperty, "Avatar.Background");
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);

        // Inside a fixed circle, so it does not grow with the font size.
        Child = person.IsGroup
            ? Center(Ui.Icon("Icon.Group", Sizes.SmallIcon, "Avatar.Foreground"))
            : Center(new TextBlock { Text = PersonKey.InitialsOf(person.Name), FontSize = 10 }.Token(TextBlock.ForegroundProperty, "Avatar.Foreground"));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_pictures is not null && !_hasPicture)
        {
            _pictures.Learned += OnLearned;
            _ = AskAsync(_pictures);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _pictures?.Learned -= OnLearned;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnLearned(object? sender, string id)
    {
        if (string.Equals(id, _person.Id, StringComparison.OrdinalIgnoreCase))
        {
            Dispatcher.UIThread.Post(() => _ = AskAsync(_pictures!));
        }
    }

    private async Task AskAsync(PersonPictures pictures)
    {
        if (!_hasPicture && await (_once?.GetAsync(_person) ?? pictures.GetAsync(_person)) is { } bytes && Decode(bytes) is { } picture)
        {
            _hasPicture = true;
            Child = new Image { Source = picture, Stretch = Avalonia.Media.Stretch.UniformToFill };
        }
    }

    private static Bitmap? Decode(byte[] bytes)
    {
        if (_decoded.TryGetValue(bytes, out var known))
        {
            return known;
        }

        try
        {
            using var stream = new MemoryStream(bytes);
            var picture = Bitmap.DecodeToWidth(stream, (int)Sizes.Avatar * 4);
            _decoded.AddOrUpdate(bytes, picture);
            return picture;
        }
#pragma warning disable CA1031 // A picture that cannot be read leaves the initials, whatever is wrong with it.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private static Control Center(Control content)
    {
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        return content;
    }
}
