using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Images;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Mentions;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>A text made Markdown: kept with its HTML, because converting a long one takes long and is done once, when asked.</summary>
public sealed record ConvertedText(string Html, string Markdown);

/// <summary>
/// One long text of the Edit form: a box with Write and Preview when it is Markdown or empty, else the text as it reads, with
/// why it cannot be changed here. An HTML one can be made Markdown, only when asked (<see cref="Convert"/>).
/// A text typed before the field stopped taking one stays, until its writer drops it.
/// </summary>
public sealed partial class EditedText : ObservableObject
{
    private const string OlderFormatting = "This text uses the older formatting (HTML). Saving your other changes leaves it as it is.";

    private readonly bool _isOnType;
    private readonly Action _changed;
    private string _now = string.Empty;
    private string? _html;

    /// <param name="field">The field's reference name.</param>
    /// <param name="name">What the type calls it.</param>
    /// <param name="isOnType">Whether the item's type has it.</param>
    /// <param name="images">Where images added to it are uploaded, once the form is saved.</param>
    /// <param name="changed">Told when the text, a person chosen in it or its images changed.</param>
    /// <param name="writing">What it suggests while it is typed; null: nothing.</param>
    public EditedText(string field, string name, bool isOnType, ImageTarget images, Action changed, TextWriting? writing = null)
    {
        Field = field;
        Name = name;
        _isOnType = isOnType;
        _changed = changed;
        Images = new TextImages(images, ImageWords.Edit, () => Text, text => Text = text);
        Images.Changed += (_, _) => _changed();
        Mentions = new TextMentions(writing ?? new TextWriting());
        Mentions.Marked += () =>
        {
            OnPropertyChanged(nameof(MentionRanges));
            _changed();
        };
    }

    /// <summary>The people named in it, and what it suggests.</summary>
    public TextMentions Mentions { get; }

    /// <summary>Where the names stand that are sent as mentions.</summary>
    public IReadOnlyList<(int Start, int Length)> MentionRanges => Mentions.Ranges;

    /// <summary>The images added to it, while it can be typed in.</summary>
    public TextImages Images { get; }

    public string Field { get; }

    public string Name { get; }

    /// <summary>What the box shows: a person who is known by <c>@Name</c>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewText), nameof(MentionRanges))]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWriting), nameof(PreviewText))]
    public partial bool IsPreviewing { get; set; }

    /// <summary>What Azure DevOps said is wrong with it, or null.</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>Whether it can be typed in.</summary>
    public bool CanType { get; private set; }

    /// <summary>It holds a text of the user's that can no longer be saved here.</summary>
    public bool IsStranded { get; private set; }

    public bool IsWriting => CanType && !IsPreviewing;

    /// <summary>The text while its preview shows, else null: typing renders nothing.</summary>
    public string? PreviewText => IsPreviewing && CanType ? Mentions.Sent : null;

    /// <summary>The item's own text where it cannot be changed; else null.</summary>
    public WorkItemText? ReadOnly { get; private set; }

    /// <summary>What the text in the box was made from, or null: saving it makes the field Markdown for good.</summary>
    public ConvertedText? ConvertedFrom { get; private set; }

    /// <summary>What saving a converted text does; null for any other.</summary>
    public string? Warning => ConvertedFrom is null ? null
        : $"{Subject} uses the older formatting. Saving turns it into Markdown for good. Check the preview first.";

    // Another field goes by its name: whether that is one or several ("Acceptance Criteria") is the process's.
    private string Subject => Field == WorkItem.DescriptionField ? "This description" : Name;

    /// <summary>Whether it can be asked for as Markdown: it is HTML, and was not refused.</summary>
    public bool CanConvert => _html is not null && !CanType && !IsStranded && Refusal is null;

    /// <summary>Why this HTML cannot become Markdown here, once asked.</summary>
    public string? Refusal { get; private set; }

    /// <summary>Why it cannot be changed here, or what saving does with it; null for nothing to say.</summary>
    public string? Note { get; private set; }

    /// <summary>What the user's text is as it is sent and kept, or null while they have none to say (a read-only text).</summary>
    public string? Mine => CanType || IsStranded ? Mentions.Sent : null;

    /// <summary>What is in the box is not what the item has.</summary>
    internal bool IsChanged => CanType && Mentions.Sent != _now;

    /// <summary>Shows it as <paramref name="item"/> has it, with <paramref name="mine"/> in its place when the user typed one.</summary>
    /// <param name="item">The item.</param>
    /// <param name="mine">What the user typed, or null.</param>
    /// <param name="convertedFrom">What that text was made from, or null.</param>
    public void Show(EditedItem item, string? mine, ConvertedText? convertedFrom = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var kind = item.KindOf(Field);
        _html = _isOnType && kind == EditTextKind.Html ? item.TextOf(Field) : null;
        ConvertedFrom = mine is not null && convertedFrom is not null && convertedFrom.Html == _html ? convertedFrom : null;
        Refusal = null;
        CanType = _isOnType && (item.TakesText(Field) || ConvertedFrom is not null);
        IsStranded = !CanType && mine is not null;
        IsPreviewing = false;
        ReadOnly = CanType ? null : WorkItemText.Of(item.TextOf(Field), item.FormatOf(Field));
        _now = CanType && ConvertedFrom is null ? item.TypedTextOf(Field) : string.Empty;
        Note = !_isOnType ? $"{item.Type} has no field for this text."
            : ConvertedFrom is not null ? null
            : kind switch
            {
                EditTextKind.Html => OlderFormatting,
                EditTextKind.Unmarked => "Azure DevOps does not say how this text is formatted, so it can only be changed in the browser. Saving your other changes leaves it as it is.",
                EditTextKind.Empty => "What you type is saved as Markdown.",
                EditTextKind.Markdown => null,
            };
        if (mine is null)
        {
            Images.Clear();
        }

        Text = Mentions.Show(mine ?? _now);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>
    /// The HTML as Markdown in the box, when that loses nothing; else what would be lost, and it stays as it is. Nothing is
    /// sent, and <see cref="KeepHtml"/> takes it back.
    /// </summary>
    [RelayCommand]
    public void Convert()
    {
        if (!CanConvert)
        {
            return;
        }

        var conversion = HtmlConversion.Of(_html!);
        if (conversion.Markdown is not { } markdown)
        {
            Refusal = $"{Subject} cannot become Markdown here without a loss. What stands in the way: {WordText.Join([.. conversion.Losses])}. "
                + "Change it in the browser. Saving your other changes leaves it as it is.";
            Note = null;
            OnPropertyChanged(string.Empty);
            return;
        }

        (ConvertedFrom, CanType, ReadOnly, Note) = (new(_html!, markdown), true, null, null);
        Text = Mentions.Show(markdown);
        OnPropertyChanged(string.Empty);
        _changed();
    }

    /// <summary>The converted text goes, with what was typed in it; the item's HTML shows again.</summary>
    [RelayCommand]
    private void KeepHtml()
    {
        (ConvertedFrom, CanType, IsPreviewing) = (null, false, false);
        ReadOnly = WorkItemText.Of(_html, "html");
        Note = OlderFormatting;
        Images.Clear();
        Text = string.Empty;
        OnPropertyChanged(string.Empty);
        _changed();
    }

    /// <summary>The user's text goes; the item's own shows.</summary>
    [RelayCommand]
    public void Drop()
    {
        IsStranded = false;
        Images.Clear();
        Text = Mentions.Show(_now);
        OnPropertyChanged(string.Empty);
        _changed();
    }

    [RelayCommand]
    private void ShowWrite() => IsPreviewing = false;

    [RelayCommand]
    private void ShowPreview() => IsPreviewing = true;

    // The mentions and the images follow the text first, then the images tell what goes for all.
    partial void OnTextChanged(string value)
    {
        Mentions.Update(value);
        Images.TextChanged();
    }
}
