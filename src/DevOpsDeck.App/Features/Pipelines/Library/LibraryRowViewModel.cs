using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>One variable group of the Library, updated in place.</summary>
/// <param name="id">The group's id.</param>
public sealed partial class LibraryRowViewModel(int id) : FetchedRow, ICopiedByName
{
    public int Id { get; } = id;

    public string IdText => Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>What it was last updated with.</summary>
    [ObservableProperty]
    public partial LibraryGroup? Group { get; private set; }

    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    /// <summary>The row's right side (<see cref="LibraryRules.RowText"/>).</summary>
    [ObservableProperty]
    public partial string MetaText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>The group as the footer and the notices name it.</summary>
    public string SubjectName => Name;

    string ICopiedByName.CopyHeader => "Copy name";

    string ICopiedByName.CopyAction => LibraryActions.CopyName.Name;

    public void Update(LibraryGroup group, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(group);
        Name = group.Name;
        MetaText = LibraryRules.RowText(group, now);
        ToolTip = LibraryRules.ToolTip(group, now);
        Group = group;
    }

    public override string ToString() => $"Variable group {IdText}";
}

/// <summary>What the pane's table shows in a cell.</summary>
public closed record VariableText
{
    public sealed override string ToString() => "Text";
}

/// <summary>A name or a value, with the places the filter found in it.</summary>
public sealed record MarkedTextContent(string Text, IReadOnlyList<CharRange> Marks) : VariableText;

/// <summary>What stands in a value's place. It is not the value: it is drawn otherwise, and the filter marks nothing in it.</summary>
public sealed record PlaceholderText(string Words) : VariableText;

/// <summary>
/// One variable of the group shown: a line of the pane's table. A refresh and the filter update it in place, and what did not
/// change stays the same object, so the table draws only what changed and a text selection stays.
/// </summary>
public sealed partial class LibraryVariableRow : ObservableObject
{
    public LibraryVariableRow(LibraryVariable variable, IReadOnlyList<string> words)
    {
        Variable = variable ?? throw new ArgumentNullException(nameof(variable));
        Name = Marked(variable.Name, words, before: null);
        Value = TextOf(variable.Value, words, before: null);
    }

    public LibraryVariable Variable { get; private set; }

    [ObservableProperty]
    public partial MarkedTextContent Name { get; private set; }

    /// <summary>The value, or what stands in its place.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSecret), nameof(AccessibleName))]
    public partial VariableText Value { get; private set; }

    /// <summary>Whether its value is what was copied last, until the cursor leaves it or the value is another.</summary>
    [ObservableProperty]
    public partial bool IsCopied { get; set; }

    /// <summary>Whether the filter found something in it.</summary>
    public bool IsFound => Name.Marks.Count > 0 || Value is MarkedTextContent { Marks.Count: > 0 };

    public bool IsSecret => Variable.Value is LibraryValue.Secret;

    /// <summary>The row in a screen reader's words.</summary>
    public string AccessibleName => $"{Variable.Name}: {Value switch { MarkedTextContent value => value.Text, PlaceholderText other => other.Words }}";

    /// <summary>The same variable as read again, or with what the filter finds now.</summary>
    public void Update(LibraryVariable variable, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(variable);
        IsCopied = IsCopied && Variable.Value == variable.Value;
        Variable = variable;
        Name = Marked(variable.Name, words, Name);
        Value = TextOf(variable.Value, words, Value);
    }

    public override string ToString() => "Variable";

    private static VariableText TextOf(LibraryValue value, IReadOnlyList<string> words, VariableText? before) => value switch
    {
        LibraryValue.Shown { Text.Length: > 0 } shown => Marked(shown.Text, words, before),
        LibraryValue.Shown => new PlaceholderText("empty"),
        LibraryValue.Secret => new PlaceholderText(LibraryRules.SecretText),
        LibraryValue.Missing => new PlaceholderText("no value"),
    };

    private static MarkedTextContent Marked(string text, IReadOnlyList<string> words, VariableText? before)
    {
        var marks = LibraryRules.Marks(text, words);
        return before is MarkedTextContent same && same.Text == text && same.Marks.SequenceEqual(marks) ? same : new(text, marks);
    }
}
