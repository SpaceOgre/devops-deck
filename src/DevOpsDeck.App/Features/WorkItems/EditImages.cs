using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// The images added to the long texts of the Edit form, as one: uploaded by the confirmed save and nothing before it, the
/// check included, then the save is sent with their addresses.
/// </summary>
public sealed partial class EditImages : ObservableObject
{
    private readonly string _place;
    private readonly IReadOnlyList<EditedText> _texts;

    /// <param name="place">What the texts belong to, in words.</param>
    /// <param name="texts">The form's long texts.</param>
    public EditImages(string place, IReadOnlyList<EditedText> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        (_place, _texts) = (place, texts);
        foreach (var text in texts)
        {
            text.Images.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TextImages.Failure))
                {
                    OnPropertyChanged(nameof(Failure));
                }
            };
        }
    }

    /// <summary>Why the last save did not go through, whichever text's image it was.</summary>
    public ImageFailure? Failure => Typed.Select(t => t.Images.Failure).FirstOrDefault(f => f is not null);

    /// <summary>Asks for an image file; null leaves the button out.</summary>
    public Func<Task<string?>>? Pick
    {
        get;
        set
        {
            field = value;
            foreach (var text in _texts)
            {
                text.Images.Pick = value;
            }
        }
    }

    /// <summary>Whether the app is still on the form's connection: asked before each upload.</summary>
    public Func<bool> GoesOn { get; set; } = () => true;

    private IEnumerable<EditedText> Typed => _texts.Where(t => t.CanType);

    private int Count => Typed.Sum(t => t.Images.ToUpload.Count);

    /// <summary>Why the texts cannot be saved as they are, or null.</summary>
    public string? Problem => Typed.Select(t => t.Images.Problem).FirstOrDefault(p => p is not null);

    /// <summary>The uploads the save sends first.</summary>
    public IEnumerable<WriteRequest> Requests => Typed.SelectMany(t => t.Images.Requests);

    /// <summary><c>1 field changed, 1 new image</c>.</summary>
    public string InFoot(int fields) =>
        $"{WordText.Count(fields, "field")} changed{(Count is > 0 and var count ? $", {WordText.Count(count, "new image")}" : string.Empty)}";

    /// <summary><paramref name="consequence"/>, and what happens to the images.</summary>
    public string InReview(string consequence) => string.Join(
        ' ', new[] { consequence, TextImages.UploadsInWords(Count, _place) }.Concat(Typed.Where(t => t.IsChanged).Select(t => t.Images.Missing)).OfType<string>());

    /// <summary>The changes as the request shows them: an address not known yet in words.</summary>
    public EditedChanges AsShown(EditedChanges changes) => With(changes, (images, text) => images.AsShown(text));

    /// <summary>The changes with the address of each image that is in Azure DevOps.</summary>
    public EditedChanges WithAddresses(EditedChanges changes) => With(changes, (images, text) => images.WithAddresses(text));

    /// <summary>What is kept with a closed form: its images not in Azure DevOps yet, by field; the others are in the text by address.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<TextImageRow>> Kept =>
        _texts.ToDictionary(t => t.Field, IReadOnlyList<TextImageRow> (t) => [.. t.Images.Rows.Where(r => r.Address is null)]);

    /// <summary>Completes when no image is being read.</summary>
    public Task WhenAddedAsync() => Task.WhenAll(_texts.Select(t => t.Images.WhenAddedAsync));

    /// <summary>For <c>--action</c>: <c>description-image:</c> and <c>acceptance-image:</c> add the file at a path, as dropping it does.</summary>
    public bool Fill(string name, string path)
    {
        var field = name switch
        {
            "description-image" => WorkItem.DescriptionField,
            "acceptance-image" => WorkItem.AcceptanceCriteriaField,
            _ => null,
        };
        if (_texts.FirstOrDefault(t => t.Field == field && t.CanType) is not { } text)
        {
            return false;
        }

        _ = text.Images.AddAsync([ImageFile.FromPath(path)]);
        return true;
    }

    /// <summary>Puts back what an earlier form kept.</summary>
    public void Take(IReadOnlyDictionary<string, IReadOnlyList<TextImageRow>>? kept)
    {
        foreach (var text in _texts)
        {
            text.Images.Take(kept?.GetValueOrDefault(text.Field) ?? []);
        }
    }

    /// <summary>
    /// Uploads what the changed texts show and gives the changes with the addresses; throws <see cref="ActionFailedException"/>
    /// when one does not go through, so nothing is saved without it.
    /// </summary>
    public async Task<EditedChanges> UploadAsync(EditedChanges changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changes);
        foreach (var text in _texts)
        {
            // Also of a text that is not part of this save any more.
            text.Images.ClearFailure();
        }

        var sent = changes.Texts;
        List<EditedText> changed = [.. Typed.Where(t => changes.Texts.ContainsKey(t.Field))];
        foreach (var text in changed)
        {
            var elsewhere = AlreadyThere(changed.Where(t => t != text));
            sent = sent.SetItem(text.Field, await text.Images.UploadAsync(changes.Texts[text.Field], GoesOn, elsewhere, cancellationToken));
        }

        return changes with { Texts = sent };
    }

    /// <summary>What a failure after the uploads adds: they are not sent again. Empty when there were none.</summary>
    public string AfterFailure()
    {
        var count = AlreadyThere(Typed);
        return count == 0 ? string.Empty : $" {TextImages.AlreadyThere(count)}";
    }

    private static int AlreadyThere(IEnumerable<EditedText> texts) => texts.Sum(t => t.Images.Rows.Count(r => r is { IsInText: true, Address: not null }));

    private EditedChanges With(EditedChanges changes, Func<TextImages, string, string> change)
    {
        ArgumentNullException.ThrowIfNull(changes);
        return _texts.Any(t => t.Images.Rows.Count > 0)
            ? changes with { Texts = changes.Texts.ToImmutableSortedDictionary(t => t.Key, t => _texts.FirstOrDefault(e => e.Field == t.Key) is { } text ? change(text.Images, t.Value) : t.Value) }
            : changes;
    }
}
