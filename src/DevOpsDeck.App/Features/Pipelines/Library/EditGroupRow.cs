using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>One variable in the Edit dialog: its name and value as typed, against what was read.</summary>
public sealed partial class EditGroupRow : ObservableObject
{
    private readonly EditGroupForm _form;
    private readonly System.Text.Json.Nodes.JsonObject? _from;
    private bool _filling;

    internal EditGroupRow(EditGroupForm form, GroupVariable? original, VariableEdit? edit)
    {
        _form = form;
        Original = original;
        _from = (edit as VariableEdit.Add)?.From;
        _filling = true;
        Fill(edit);
        _filling = false;
    }

    /// <summary>The variable as it was read; null for a new one.</summary>
    public GroupVariable? Original { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>What is typed. For a secret that is there: empty leaves it as it is.</summary>
    [ObservableProperty]
    public partial string Value { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSecret { get; private set; }

    [ObservableProperty]
    public partial bool IsRemoved { get; private set; }

    /// <summary>A secret typed before was sent, and is let go of: it is typed again or not saved.</summary>
    [ObservableProperty]
    public partial bool IsValueGone { get; private set; }

    /// <summary>What is wrong with the name or the value, or null.</summary>
    [ObservableProperty]
    public partial string? Error { get; internal set; }

    public bool IsNew => Original is null;

    /// <summary>Whether the value has line breaks, so its box shows and takes them.</summary>
    public bool HasLines => GroupEditRules.HasLineBreak(Value) || GroupEditRules.HasLineBreak(Original?.Value ?? string.Empty);

    /// <summary>Whether its box takes line breaks: it has some, or text is being pasted, which a box of one line would cut.</summary>
    [ObservableProperty]
    public partial bool IsPasting { get; set; }

    public bool TakesLines => IsPasting || HasLines;

    /// <summary>What Enter writes in a value with line breaks: what it has already, never the computer's own.</summary>
    public string LineBreak => (Original?.Value ?? Value).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>What hides a secret while it is typed; a box with it copies nothing either.</summary>
    public char Mask => IsSecret ? '•' : '\0';

    public bool CanType => !IsRemoved;

    // A plain variable that becomes a secret with the value it has: that value is not in the box, so what is typed takes its place.
    private bool KeepsOld => IsSecret && Original is { IsSecret: false, Value.Length: > 0 } && Value.Length == 0;

    /// <summary>Whether another variable has the name this one had when it was read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note))]
    public partial bool IsOldNameTaken { get; internal set; }

    /// <summary>
    /// Whether the box hides a value nobody typed since it became a secret: the first letter then replaces all of it, as nobody can
    /// see what they would add to.
    /// </summary>
    public bool TypingReplaces { get; private set; }

    public bool CanMakeSecret => !IsSecret && !IsRemoved;

    /// <summary>Whether the row offers it: a new secret has a button of its own, and a changed value is made secret before it is typed.</summary>
    public bool OffersSecret => CanMakeSecret && !IsMarked;

    public string? StateText => IsRemoved ? "removed" : IsNew ? "new" : Edit is null ? null : "changed";

    public bool IsMarked => StateText is not null;

    public string ActionText => IsRemoved || (!IsNew && Edit is not null) ? "Undo" : "Remove";

    public string ActionName => $"{ActionText} {(Name.Length > 0 ? Name : "the new variable")}";

    public string MakeSecretName => $"Make {(Name.Length > 0 ? Name : "the new variable")} secret";

    public string ValueName => $"Value of {(Name.Length > 0 ? Name : "the new variable")}";

    public string Placeholder =>
        IsValueGone ? "Type the value again"
        : Original is { IsSecret: true } ? "Type a new value, or leave it as it is"
        : KeepsOld ? "Keeps its value, or type another"
        : IsSecret ? "Type the secret's value"
        : Original is { Value: null } ? "Azure DevOps sent no value"
        : string.Empty;

    /// <summary>What cannot be seen in the value, or what follows from the change; null for nothing.</summary>
    public string? Note
    {
        get
        {
            if (IsRemoved)
            {
                return null;
            }

            List<string> notes = [];
            if (Original is { } original && Name != original.Name)
            {
                notes.Add(IsOldNameTaken ? "Pipelines that use the old name get the other variable that has it now." : "Pipelines that use the old name get nothing.");
            }

            if (GroupEditRules.NameNote(Name) is { } name)
            {
                notes.Add(name);
            }

            if (IsSecret && Original is not { IsSecret: true })
            {
                notes.Add("Once saved it cannot be seen, nor made plain again here.");
            }

            if (GroupEditRules.WhitespaceNote(Value, IsSecret) is { } unseen)
            {
                notes.Add(unseen);
            }

            return notes.Count == 0 ? null : string.Join(' ', notes);
        }
    }

    /// <summary>What this row changes, or null when it is as it was read.</summary>
    public VariableEdit? Edit
    {
        get
        {
            if (Original is not { } original)
            {
                return new VariableEdit.Add(Name, Value, IsSecret, IsValueGone, _from);
            }

            if (IsRemoved)
            {
                return new VariableEdit.Remove(original.Name);
            }

            var value = IsSecret ? Value.Length > 0 && (original.IsSecret || Value != original.Value) ? Value : null : Value != (original.Value ?? string.Empty) ? Value : null;
            var change = new VariableEdit.Change(original.Name, Name == original.Name ? null : Name, IsValueGone ? null : value, IsSecret && !original.IsSecret, IsValueGone);
            return change is { NewName: null, NewValue: null, MakesSecret: false, IsValueGone: false } ? null : change;
        }
    }

    /// <summary>What must be put right in this row before a review, or null; <paramref name="twice"/> are the names more than one row has.</summary>
    internal string? Check(IReadOnlySet<string> twice)
    {
        if (IsRemoved || Edit is not { } edit)
        {
            return null;
        }

        var isNamed = edit is VariableEdit.Add or VariableEdit.Change { NewName: not null };
        return isNamed && string.IsNullOrWhiteSpace(Name) ? "Give the variable a name."
            : isNamed && Name != Name.Trim() ? "The name starts or ends with a space."
            : isNamed && twice.Contains(Name) ? $"There is another variable called {Name}; names must differ by more than case."
            : IsValueGone ? "Type the value again: the app does not keep a secret."
            : IsSecret && Value.Length == 0 && !KeepsOld && Original is not { IsSecret: true } ? "Type the secret's value."
            : Original is { IsSecret: true } && Name != Original.Name && Value.Length == 0 ? "Type the secret's value too: it does not follow to another name."
            : null;
    }

    /// <summary>Lets go of a value that became, or is, a secret: after it was sent, and when the dialog closes.</summary>
    internal void ForgetSecret(bool wasSent)
    {
        if (!IsSecret || IsRemoved || (Value.Length == 0 && !IsNew))
        {
            return;
        }

        _filling = true;
        Value = string.Empty;
        IsValueGone = wasSent;
        _filling = false;
        Refresh();
    }

    /// <summary>Remove, or Undo on a row that is changed or removed.</summary>
    [RelayCommand]
    internal void RemoveOrUndo()
    {
        if (IsNew)
        {
            _form.Drop(this);
            return;
        }

        var undo = IsRemoved || Edit is not null;
        _filling = true;
        Fill(null);
        IsRemoved = !undo;
        _filling = false;
        Changed();
    }

    [RelayCommand]
    internal void MakeSecret()
    {
        if (!CanMakeSecret)
        {
            return;
        }

        _filling = true;
        if (Original is { } original && Value == (original.Value ?? string.Empty))
        {
            Value = string.Empty;
        }

        TypingReplaces = Value.Length > 0;
        IsSecret = true;
        _filling = false;
        Changed();
    }

    partial void OnNameChanged(string value) => Changed();

    partial void OnIsSecretChanged(bool value) => Changed();

    partial void OnValueChanged(string value)
    {
        if (!_filling)
        {
            IsValueGone = false;
            IsPasting = false;
            TypingReplaces = false;
        }

        Changed();
    }

    private void Fill(VariableEdit? edit)
    {
        (Name, Value, IsSecret, IsRemoved, IsValueGone) = edit switch
        {
            VariableEdit.Add add => (add.Name, add.IsValueGone ? string.Empty : add.Value, add.IsSecret, false, add.IsValueGone),
            VariableEdit.Change change => (
                change.NewName ?? change.Name,
                change.IsValueGone ? string.Empty : change.NewValue ?? (change.MakesSecret ? string.Empty : Original?.Value) ?? string.Empty,
                change.MakesSecret || Original?.IsSecret == true,
                false,
                change.IsValueGone),
            VariableEdit.Remove => (Original?.Name ?? string.Empty, Original?.Value ?? string.Empty, Original?.IsSecret == true, true, false),
            null => (Original?.Name ?? string.Empty, Original?.Value ?? string.Empty, Original?.IsSecret == true, false, false),
        };
        TypingReplaces = IsSecret && Value.Length > 0;
    }

    private void Changed()
    {
        if (!_filling)
        {
            Refresh();
            _form.RowChanged();
        }
    }

    partial void OnIsPastingChanged(bool value) => OnPropertyChanged(nameof(TakesLines));

    private void Refresh() => OnPropertyChanged(string.Empty);

    public override string ToString() => "Variable row";
}
