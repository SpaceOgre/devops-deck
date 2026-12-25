using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Features.WorkItems;

/// <summary>One changed field in the Edit form's review, or one of the other person's: what it was and what it becomes.</summary>
/// <param name="name">The field.</param>
/// <param name="before">Its value before; empty for a long text.</param>
/// <param name="after">Its value after; for a long text what is added and removed.</param>
/// <param name="lines">A long text's lines added and removed.</param>
public sealed partial class EditReviewRow(string name, string before, string after, IReadOnlyList<ChangedLine>? lines = null) : ObservableObject
{
    /// <summary>The field's reference name, for a change of the other person's.</summary>
    public string Field { get; init; } = string.Empty;

    public string Name { get; } = name;

    public string Before { get; } = before;

    public string After { get; } = after;

    public IReadOnlyList<ChangedLine> Lines { get; } = lines ?? [];

    /// <summary>What the values do not say (<c>Closed is a completed state.</c>), or null.</summary>
    [ObservableProperty]
    public partial string? Note { get; set; }

    /// <summary>The row as one text, which wraps: <c>New → Under review</c>.</summary>
    public string Change => Before.Length == 0 ? After : $"{Before} → {After}";

    public bool HasLines => Lines.Count > 0;

    /// <summary>Whether the lines show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText), nameof(ToggleName), nameof(ShownLines))]
    public partial bool IsOpen { get; set; }

    /// <summary>The lines while they are open: nothing is built before.</summary>
    public IReadOnlyList<ChangedLine> ShownLines => IsOpen ? Lines : [];

    public string ToggleText => IsOpen ? "Hide" : "Show";

    public string ToggleName => $"{ToggleText} the lines changed in {Name}";

    /// <summary>For a field both changed: takes the other person's value; null when only they changed it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBoth))]
    public partial IRelayCommand? UseTheirs { get; set; }

    /// <summary>The user had changed it too, at some time in this conflict.</summary>
    public bool WasMine { get; set; }

    public bool IsBoth => UseTheirs is not null;

    public string UseTheirsName => $"Use their {Name} and drop mine";

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;
}
