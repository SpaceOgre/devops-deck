using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Shared.Images;

/// <summary>
/// Joins a text box to its <see cref="TextImages"/>: an image pasted or dropped on it is added to them, and what the list
/// changes in the text goes through the box's own editing. Pasting text is the box's alone: this only looks at the
/// clipboard beside it, and does nothing when there is any text on it.
/// </summary>
public sealed class ImageInput : ITextImageBox
{
    /// <summary>The images of a box, for a view that has nothing else to join.</summary>
    public static readonly AttachedProperty<TextImages?> ImagesProperty =
        AvaloniaProperty.RegisterAttached<ImageInput, TextBox, TextImages?>("Images");

    private static readonly AttachedProperty<ImageInput?> _inputProperty =
        AvaloniaProperty.RegisterAttached<ImageInput, TextBox, ImageInput?>("Input");

    private static readonly TimeSpan _clipboardAnswers = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _clipboardGives = TimeSpan.FromSeconds(10);

    private readonly TextBox _box;

    // Whether the caret stands where the person put it: not in a text shown by the app that was never clicked into.
    private bool _hasCaret;
    private TextImages? _images;

    static ImageInput() => ImagesProperty.Changed.AddClassHandler<TextBox>((box, e) =>
    {
        if (box.GetValue(_inputProperty) is not { } input)
        {
            box.SetValue(_inputProperty, input = new ImageInput(box)
            {
                Changing = (start, end) => MentionBox.GetMentions(box)?.Session.Draft.Expect(start, end, TextEditKind.Insert),
            });
        }

        input.Images = e.GetNewValue<TextImages?>();
    });

    public ImageInput(TextBox box)
    {
        _box = box ?? throw new ArgumentNullException(nameof(box));
        _box.PastingFromClipboard += OnPasting;
        _box.GotFocus += OnGotFocus;
        _box.TextChanged += OnTextChanged;
        _box.AddHandler(DragDrop.DragOverEvent, OnDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        _box.AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    public static TextImages? GetImages(TextBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        return box.GetValue(ImagesProperty);
    }

    public static void SetImages(TextBox box, TextImages? value)
    {
        ArgumentNullException.ThrowIfNull(box);
        box.SetValue(ImagesProperty, value);
    }

    /// <summary>The images of the text in the box now; null: it takes none.</summary>
    public TextImages? Images
    {
        get => _images;
        set
        {
            if (ReferenceEquals(_images?.Box, this))
            {
                _images!.Box = null;
            }

            _images = value;
            _images?.Box = this;
            DragDrop.SetAllowDrop(_box, value is not null);
        }
    }

    /// <summary>Told which part of the text changes next, before it does (the mentions in it move).</summary>
    public Action<int, int>? Changing { get; init; }

    /// <summary>Stops listening: the box is another one now.</summary>
    public void Detach()
    {
        Images = null;
        _box.PastingFromClipboard -= OnPasting;
        _box.GotFocus -= OnGotFocus;
        _box.TextChanged -= OnTextChanged;
        _box.RemoveHandler(DragDrop.DragOverEvent, OnDragOver);
        _box.RemoveHandler(DragDrop.DropEvent, OnDrop);
    }

    (string Text, int Caret) ITextImageBox.Now
    {
        get
        {
            var text = _box.Text ?? string.Empty;
            var caret = !_hasCaret ? text.Length : _box.SelectionStart == _box.SelectionEnd ? _box.CaretIndex : Math.Max(_box.SelectionStart, _box.SelectionEnd);
            return (text, Math.Clamp(caret, 0, text.Length));
        }
    }

    int? ITextImageBox.Room => _box.MaxLength > 0 ? Math.Max(0, _box.MaxLength - (_box.Text?.Length ?? 0)) : null;

    void ITextImageBox.Replace(int start, int length, string text)
    {
        Changing?.Invoke(start, start + length);
        _box.SelectionStart = start;
        _box.SelectionEnd = start + length;
        _box.SelectedText = text;
        _box.SelectionStart = _box.SelectionEnd = _box.CaretIndex = start + text.Length;
        _hasCaret = true;
        if (_box.IsEffectivelyVisible)
        {
            _box.Focus();
        }
    }

    private void OnGotFocus(object? sender, RoutedEventArgs e) => _hasCaret = true;

    // Another text than the one it was in: the end of it is the place to add to.
    private void OnTextChanged(object? sender, TextChangedEventArgs e) => _hasCaret &= _box.IsFocused;

    // Told before the clipboard is read, so nothing is sent between the paste and the image.
    private void OnPasting(object? sender, RoutedEventArgs e)
    {
        if (_images is { } images && TopLevel.GetTopLevel(_box)?.Clipboard is { } clipboard)
        {
            _ = images.AddAsync(() => PastedAsync(images, clipboard));
        }
    }

    private async Task<IReadOnlyList<ImageFile>> PastedAsync(TextImages images, IClipboard clipboard)
    {
        try
        {
            return await OnClipboardAsync(clipboard.TryGetDataAsync, _clipboardAnswers) is { Count: > 0 } files && ReferenceEquals(images, _images) ? files : [];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Another program holds the clipboard, or does not answer: as with text, nothing is pasted.
            return [];
        }
    }

    /// <summary>
    /// The images on the clipboard, none when there is text on it. Sending waits for this, so a clipboard that does not say
    /// within <paramref name="answers"/> what it holds, or then does not give it, ends in a <see cref="TimeoutException"/>.
    /// </summary>
    internal static async Task<IReadOnlyList<ImageFile>> OnClipboardAsync(Func<Task<IAsyncDataTransfer?>> clipboard, TimeSpan answers)
    {
        var holdsNoText = new TaskCompletionSource();
        var reading = ReadAsync(clipboard, holdsNoText);
        await Task.WhenAny(reading, holdsNoText.Task).WaitAsync(answers);
        return await reading.WaitAsync(_clipboardGives);
    }

    // Text always wins: a cell or a paragraph copied elsewhere comes as text and as a picture of it.
    private static async Task<IReadOnlyList<ImageFile>> ReadAsync(Func<Task<IAsyncDataTransfer?>> clipboard, TaskCompletionSource holdsNoText)
    {
        using var data = await clipboard();
        if (data is null || !string.IsNullOrEmpty(await data.TryGetTextAsync()))
        {
            return [];
        }

        holdsNoText.TrySetResult();
        if (await data.TryGetFilesAsync() is { Length: > 0 } files)
        {
            return Files(files);
        }

        return await data.TryGetBitmapAsync() is { } picture
            ? [new ImageFile(null, () => Task.Run(byte[]? () =>
            {
                using (picture)
                {
                    var png = new MemoryStream();
                    picture.Save(png, PngBitmapEncoderOptions.Default);
                    return png.Length > PrepareImage.MaxBytes ? null : png.ToArray();
                }
            }))]
            : [];
    }

    private static IReadOnlyList<ImageFile> Files(IEnumerable<IStorageItem> items) =>
        [.. items.Select(item => new ImageFile(item.Name, () => Task.Run(async () =>
        {
            if (item is not IStorageFile file)
            {
                throw new IOException("A folder is no image.");
            }

            await using var content = await file.OpenReadAsync();
            return await ImageFile.ReadAllAsync(content);
        })))];

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (_images is not null && e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (_images is { } images && e.DataTransfer.TryGetFiles() is { Length: > 0 } files)
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
            _ = images.AddAsync(Files(files));
        }
    }
}
