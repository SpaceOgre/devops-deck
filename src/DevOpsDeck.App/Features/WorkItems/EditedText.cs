using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>
/// One long text of the Edit form: a box with Write and Preview when it is Markdown or empty, else the text as it reads, with
/// why it cannot be changed here. A text typed before the field stopped taking one stays, until its writer drops it.
/// </summary>
public sealed partial class EditedText : ObservableObject
{
    private readonly bool _isOnType;
    private readonly Action _changed;
    private string _now = string.Empty;

    /// <param name="field">The field's reference name.</param>
    /// <param name="name">What the type calls it.</param>
    /// <param name="isOnType">Whether the item's type has it.</param>
    /// <param name="changed">Told when the text changed.</param>
    public EditedText(string field, string name, bool isOnType, Action changed)
    {
        Field = field;
        Name = name;
        _isOnType = isOnType;
        _changed = changed;
    }

    public string Field { get; }

    public string Name { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewText))]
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
    public string? PreviewText => IsPreviewing && CanType ? Text : null;

    /// <summary>The item's own text where it cannot be changed; else null.</summary>
    public WorkItemText? ReadOnly { get; private set; }

    /// <summary>Why it cannot be changed here, or what saving does with it; null for nothing to say.</summary>
    public string? Note { get; private set; }

    /// <summary>What the user's text is, or null while they have none to say (a read-only text).</summary>
    public string? Mine => CanType || IsStranded ? Text : null;

    /// <summary>Shows it as <paramref name="item"/> has it, with <paramref name="mine"/> in its place when the user typed one.</summary>
    public void Show(EditedItem item, string? mine)
    {
        ArgumentNullException.ThrowIfNull(item);
        var kind = item.KindOf(Field);
        CanType = _isOnType && item.TakesText(Field);
        IsStranded = !CanType && mine is not null;
        IsPreviewing = false;
        ReadOnly = CanType ? null : WorkItemText.Of(item.TextOf(Field), item.FormatOf(Field));
        _now = CanType ? item.TypedTextOf(Field) : string.Empty;
        Note = !_isOnType ? $"{item.Type} has no field for this text."
            : kind switch
            {
                EditTextKind.Html => "This text uses the older formatting (HTML), so it can only be changed in the browser. Saving your other changes leaves it as it is.",
                EditTextKind.Unmarked => "Azure DevOps does not say how this text is formatted, so it can only be changed in the browser. Saving your other changes leaves it as it is.",
                EditTextKind.Empty => "What you type is saved as Markdown.",
                _ => null,
            };
        Text = mine ?? _now;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The user's text goes; the item's own shows.</summary>
    [RelayCommand]
    public void Drop()
    {
        IsStranded = false;
        Text = _now;
        OnPropertyChanged(string.Empty);
        _changed();
    }

    [RelayCommand]
    private void ShowWrite() => IsPreviewing = false;

    [RelayCommand]
    private void ShowPreview() => IsPreviewing = true;

    partial void OnTextChanged(string value) => _changed();
}
