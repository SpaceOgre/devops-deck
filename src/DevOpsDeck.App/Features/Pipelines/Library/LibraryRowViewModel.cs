using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>One variable group of the Library, updated in place.</summary>
/// <param name="id">The group's id.</param>
public sealed partial class LibraryRowViewModel(int id) : FetchedRow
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

/// <summary>A text with the places the filter found in it.</summary>
public sealed record MarkedTextContent(string Text, IReadOnlyList<CharRange> Marks)
{
    public override string ToString() => "Text";
}

/// <summary>One variable of the group shown: a line of the pane's table.</summary>
public sealed class LibraryVariableRow
{
    public LibraryVariableRow(LibraryVariable variable, IReadOnlyList<string> words)
    {
        Variable = variable ?? throw new ArgumentNullException(nameof(variable));
        Name = new(variable.Name, LibraryRules.Marks(variable.Name, words));

        // What stands in place of a value is not the value: it is drawn otherwise, and the filter marks nothing in it.
        (Value, Placeholder) = variable.Value switch
        {
            LibraryValue.Shown { Text.Length: > 0 } shown => (new MarkedTextContent(shown.Text, LibraryRules.Marks(shown.Text, words)), null),
            LibraryValue.Shown => ((MarkedTextContent?)null, "empty"),
            LibraryValue.Secret => (null, LibraryRules.SecretText),
            LibraryValue.Missing => (null, "no value"),
        };
    }

    public LibraryVariable Variable { get; }

    public MarkedTextContent Name { get; }

    /// <summary>The value; null when there is nothing to show of it.</summary>
    public MarkedTextContent? Value { get; }

    /// <summary>What stands in the value's place; null when there is one.</summary>
    public string? Placeholder { get; }

    /// <summary>Whether the filter found something in it.</summary>
    public bool IsFound => Name.Marks.Count > 0 || Value is { Marks.Count: > 0 };

    public bool IsSecret => Variable.Value is LibraryValue.Secret;

    /// <summary>The row in a screen reader's words.</summary>
    public string AccessibleName => $"{Variable.Name}: {Value?.Text ?? Placeholder}";

    public override string ToString() => "Variable";
}
