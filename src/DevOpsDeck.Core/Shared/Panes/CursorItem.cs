using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Shared.Panes;

/// <summary>One link a <c>LinkCursor</c> walks: the item (a slice's row, such as a linked work item) and whether the cursor is on it.</summary>
public sealed partial class CursorItem(object value) : ObservableObject
{
    /// <summary>The item the link shows: the row's data context.</summary>
    public object Value { get; } = value;

    [ObservableProperty]
    public partial bool IsCursor { get; set; }
}
