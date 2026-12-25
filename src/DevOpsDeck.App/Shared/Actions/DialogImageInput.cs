using System.ComponentModel;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>Joins the message dialog's box to its images (<see cref="ActionPipeline.Imaging"/>), beside the mentions' own part.</summary>
internal sealed class DialogImageInput
{
    private readonly ConfirmDialog _dialog;
    private ActionPipeline? _pipeline;
    private ImageInput? _input;
    private TextImages? _images;

    public DialogImageInput(ConfirmDialog dialog)
    {
        _dialog = dialog;
        dialog.TemplateApplied += (_, _) =>
        {
            _input?.Detach();
            _input = _dialog.CommentBox is { } box
                ? new ImageInput(box) { Changing = (start, end) => _pipeline?.Mentions?.Draft.Expect(start, end, TextEditKind.Insert) }
                : null;
            Show();
        };
    }

    public void SetPipeline(ActionPipeline? pipeline)
    {
        _pipeline?.Imaging.PropertyChanged -= OnImagingChanged;
        _pipeline = pipeline;
        _pipeline?.Imaging.PropertyChanged += OnImagingChanged;
        Show();
    }

    private void OnImagingChanged(object? sender, PropertyChangedEventArgs e) => Show();

    private void Show()
    {
        _images?.PropertyChanged -= OnImagesChanged;
        _images = _pipeline?.Imaging.Images;
        _images?.PropertyChanged += OnImagesChanged;
        _input?.Images = _images;
        Highlight();
    }

    private void OnImagesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TextImages.Ranges))
        {
            Highlight();
        }
    }

    private void Highlight() => _dialog.ImageHighlights?.Ranges = _images?.Ranges ?? [];
}
