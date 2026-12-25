using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// A field for one of the merge queue's texts: typed as the queue posts it, with a word in braces where it changes
/// (<see cref="MergeQueueText"/>), and written to the profile as an expression. An expression that this form of writing
/// cannot say exactly is shown word for word in a field of its own (<see cref="IsExpression"/>) and never rewritten. No
/// Avalonia types.
/// </summary>
public sealed partial class MergeQueueTextField : ObservableObject
{
    private readonly Action<string> _write;
    private readonly Func<string> _priorityWord;
    private bool _loading;

    /// <param name="write">Writes the expression to the draft; empty: none.</param>
    /// <param name="parts">The parts the menu offers, in its order.</param>
    /// <param name="priorityWord">The word a new priority part starts with.</param>
    public MergeQueueTextField(Action<string> write, IEnumerable<MergeQueuePieceKind> parts, Func<string>? priorityWord = null)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _write = write ?? throw new ArgumentNullException(nameof(write));
        _priorityWord = priorityWord ?? (() => string.Empty);
        PartEntries = [.. parts.Select(kind => new MenuEntry(Describe(kind), new RelayCommand(() => Insert(kind))))];
    }

    /// <summary>Raised when a part was put in, for the box to take the focus back with the caret after it.</summary>
    public event EventHandler? Inserted;

    /// <summary>The menu of the parts that can be put in where the caret is.</summary>
    public IReadOnlyList<MenuEntry> PartEntries { get; }

    /// <summary>The field's name for a screen reader.</summary>
    [ObservableProperty]
    public partial string Label { get; set; } = string.Empty;

    /// <summary>What an empty box means.</summary>
    public string? Placeholder { get; init; }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>Where the parts stand in <see cref="Text"/>, to tint them.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<(int Start, int Length)> PartRanges { get; private set; } = [];

    /// <summary>Where the caret is in <see cref="Text"/> (two-way with the box).</summary>
    [ObservableProperty]
    public partial int Caret { get; set; }

    /// <summary>A word in braces that is no part, so it counts as text; null without one.</summary>
    [ObservableProperty]
    public partial string? Warning { get; private set; }

    /// <summary>The profile has an expression that cannot be shown as a text: <see cref="Expression"/> has it as it is.</summary>
    [ObservableProperty]
    public partial bool IsExpression { get; private set; }

    [ObservableProperty]
    public partial string Expression { get; set; } = string.Empty;

    /// <summary>Whether <see cref="Expression"/>, as edited now, could be shown as a text.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowAsTextCommand))]
    public partial bool CanShowAsText { get; private set; }

    /// <summary>The text's pieces; null while an expression is shown.</summary>
    internal MergeQueueText? Typed => IsExpression ? null : MergeQueueText.Parse(Text);

    /// <summary>Shows what the profile has, writing nothing.</summary>
    public void Load(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        _loading = true;
        try
        {
            if (MergeQueueText.FromExpression(expression) is not { } text)
            {
                Expression = expression;
                IsExpression = true;
                CanShowAsText = false;
                return;
            }

            IsExpression = false;
            Expression = string.Empty;

            // What is typed stays as typed while it says the same ("{Place}").
            if (MergeQueueText.Parse(Text).ToExpression() != expression)
            {
                Text = text.ToString();
            }
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Goes on with an edited expression as a text, once it can be one.</summary>
    [RelayCommand(CanExecute = nameof(CanShowAsText))]
    public void ShowAsText() => Load(Expression);

    /// <summary>Puts a part in where the caret is.</summary>
    internal void Insert(MergeQueuePieceKind kind)
    {
        var word = _priorityWord().Trim();
        var part = MergeQueueText.PartText(kind, $" {(word.Length == 0 ? "word" : word)}");
        var at = Math.Clamp(Caret, 0, Text.Length);
        Text = Text.Insert(at, part);
        Caret = at + part.Length;
        Inserted?.Invoke(this, EventArgs.Empty);
    }

    partial void OnTextChanged(string value)
    {
        var typed = MergeQueueText.Parse(value ?? string.Empty);
        PartRanges = typed.Parts;
        Warning = typed.Unknown is not { } unknown ? null
            : $"\u201C{unknown}\u201D is none of the parts, so it counts as text. Put a part in with the button, or write {{{{ for a brace.";
        if (!_loading)
        {
            _write(typed.ToExpression());
        }
    }

    partial void OnExpressionChanged(string value)
    {
        if (!_loading)
        {
            CanShowAsText = MergeQueueText.FromExpression(value ?? string.Empty) is not null;
            _write(value ?? string.Empty);
        }
    }

    private static string Describe(MergeQueuePieceKind kind) => kind switch
    {
        MergeQueuePieceKind.Place => "Place: the number in line",
        MergeQueuePieceKind.Suffix => "Ending: st, nd, rd or th after the place",
        MergeQueuePieceKind.Priority => "Priority word: there only with priority",
        MergeQueuePieceKind.Activity => "What it is doing: shown on the page",
        MergeQueuePieceKind.Anything => "Anything: any text, or none",
        MergeQueuePieceKind.Words => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
