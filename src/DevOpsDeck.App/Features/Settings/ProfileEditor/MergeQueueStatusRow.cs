using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>A choice of a merge queue field: the file's word for it (null: left out) and it in plain words.</summary>
/// <param name="Value">What the file holds, or null when it leaves the property out.</param>
/// <param name="Text">It in words.</param>
/// <param name="Status">Its dot: the colour the Merge queue page gives it.</param>
public sealed record QueueChoice(string? Value, string Text, StatusKind Status = StatusKind.Neutral)
{
    public override string ToString() => Text;

    /// <summary>
    /// The choice for what the file holds, and the list to choose from: <paramref name="known"/>, with the file's own word
    /// last when it is none of them (the profile's check says what is wrong with it).
    /// </summary>
    internal static (IReadOnlyList<QueueChoice> Choices, QueueChoice Chosen) For(IReadOnlyList<QueueChoice> known, string? value)
    {
        if (known.FirstOrDefault(c => string.Equals(c.Value, value?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } choice)
        {
            return (known, choice);
        }

        var own = new QueueChoice(value, string.IsNullOrWhiteSpace(value) ? "Not chosen" : value);
        return ([.. known, own], own);
    }
}

/// <summary>
/// One entry of <c>mergeQueue.statuses</c> in <see cref="MergeQueueForm"/>: which of the queue's texts it is about, the
/// check's state, and what they mean. The first row that fits a text decides.
/// </summary>
public sealed partial class MergeQueueStatusRow : ObservableObject
{
    private static readonly string[] _shown = ["means", "text", "state"];

    private readonly MergeQueueForm _form;
    private bool _loading;

    internal MergeQueueStatusRow(MergeQueueForm form)
    {
        _form = form;
        Field = new MergeQueueTextField(
            expression => Write(e => ProfileNodes.SetText(e, "text", expression, removeWhenEmpty: true)),
            [MergeQueuePieceKind.Place, MergeQueuePieceKind.Suffix, MergeQueuePieceKind.Priority, MergeQueuePieceKind.Activity, MergeQueuePieceKind.Anything],
            () => form.PriorityLabel)
        {
            Placeholder = "Any text",
        };
    }

    /// <summary>The states an entry can ask for.</summary>
    public static IReadOnlyList<QueueChoice> KnownStates { get; } =
        [new(null, "Any"), .. MergeQueueExpression.States.Select(s => new QueueChoice(s, WordText.Capital(s)))];

    /// <summary>What an entry can mean.</summary>
    public static IReadOnlyList<QueueChoice> KnownMeanings { get; } =
    [
        new(MergeQueueExpression.Placed, "In the queue", StatusKind.Running),
        new(MergeQueueExpression.Waiting, "Not ready yet", StatusKind.Waiting),
        new(MergeQueueExpression.Left, "Not in the queue"),
        new(MergeQueueExpression.Removed, "Removed from queue", StatusKind.Failed),
    ];

    /// <summary>The text it is about; empty: any.</summary>
    public MergeQueueTextField Field { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(CanMoveUp), nameof(CanMoveDown))]
    public partial int Index { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMoveDown))]
    public partial int Count { get; private set; }

    /// <summary>The row in words, for its buttons and a screen reader: <c>text 2</c>.</summary>
    public string Name => $"text {Index + 1}";

    public bool CanMoveUp => Index > 0;

    public bool CanMoveDown => Index < Count - 1;

    [ObservableProperty]
    public partial IReadOnlyList<QueueChoice> States { get; private set; } = KnownStates;

    [ObservableProperty]
    public partial QueueChoice? State { get; set; } = KnownStates[0];

    [ObservableProperty]
    public partial IReadOnlyList<QueueChoice> Meanings { get; private set; } = KnownMeanings;

    [ObservableProperty]
    public partial QueueChoice? Meaning { get; set; } = KnownMeanings[0];

    /// <summary>False for something else than an entry in the list (a number): moved and removed here, changed as JSON.</summary>
    [ObservableProperty]
    public partial bool IsEditable { get; private set; } = true;

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>What else the entry has: kept, and changed in Edit as JSON.</summary>
    [ObservableProperty]
    public partial string? KeptNote { get; private set; }

    /// <summary>How many of the pull requests read so far this row decides, with one's text; null while none is known.</summary>
    [ObservableProperty]
    public partial string? FitsText { get; private set; }

    [RelayCommand]
    public void MoveUp() => _form.Move(Index, Index - 1);

    [RelayCommand]
    public void MoveDown() => _form.Move(Index, Index + 1);

    [RelayCommand]
    public void Remove() => _form.Remove(Index);

    internal void Load(JsonNode? node, int index, int count)
    {
        var entry = node as JsonObject;
        _loading = true;
        try
        {
            Index = index;
            Count = count;
            Field.Label = WordText.Capital(Name);
            Field.Load(ProfileNodes.Text(entry, "text"));
            (States, State) = QueueChoice.For(KnownStates, ProfileNodes.Has(entry, "state") ? ProfileNodes.Text(entry, "state") : null);
            (Meanings, Meaning) = QueueChoice.For(KnownMeanings, ProfileNodes.Has(entry, "means") ? ProfileNodes.Text(entry, "means") : null);
            IsEditable = node is null or JsonObject;
            KeptNote = IsEditable ? MergeQueueForm.Kept(entry, _shown) : "This is no entry the form can show: Edit as JSON changes it.";
        }
        finally
        {
            _loading = false;
        }
    }

    internal void ShowErrors(ProfileDraft draft) =>
        Error = draft.FirstUnder($"mergeQueue.statuses[{Index}]") is { } problem ? InFormWords() ?? problem.Message : null;

    // What the profile's check says in the file's words, in the form's; null: as the check says it.
    private string? InFormWords()
    {
        if (Field.Typed is not { } typed)
        {
            return null;
        }

        if (typed.Pieces.Count == 0 && State?.Value is null && Meaning?.Value is not null)
        {
            return "Write the text, or choose the check's state: this fits nothing yet.";
        }

        return Meaning?.Value == MergeQueueExpression.Placed && !typed.Has(MergeQueuePieceKind.Place)
            ? $"\u201CIn the queue\u201D needs the place: put {MergeQueueText.PartText(MergeQueuePieceKind.Place)} in the text, where the number in line stands."
            : null;
    }

    internal void ShowFits(int? count, string? example) => FitsText = count switch
    {
        null => null,
        0 => "Fits none now",
        1 => $"Fits 1 now: {example}",
        _ => $"Fits {count} now, such as: {example}",
    };

    partial void OnStateChanged(QueueChoice? value) => WriteChoice("state", value);

    partial void OnMeaningChanged(QueueChoice? value) => WriteChoice("means", value);

    // A list that is replaced selects nothing for a moment: that is no choice.
    private void WriteChoice(string property, QueueChoice? choice)
    {
        if (choice is not null)
        {
            Write(e => ProfileNodes.SetText(e, property, choice.Value, removeWhenEmpty: true));
        }
    }

    private void Write(Action<JsonObject> change)
    {
        if (!_loading)
        {
            _form.ChangeRow(Index, change);
        }
    }
}
