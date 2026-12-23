using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>One group of the list: a queue (<c>orders-api → main</c>), its rows in queue order.</summary>
/// <param name="key">The group's key (<see cref="MergeQueueGroup.Key"/>).</param>
/// <param name="selection">The page's one selection, which every group's list shows (<c>ListSelection.Rows</c>).</param>
/// <param name="forget">Forgets the queue while it is empty (the panel's <see cref="MergeQueuePanel.ForgetQueue"/>).</param>
public sealed partial class MergeQueueGroupViewModel(string key, IRowSelection selection, Action<string>? forget = null) : ObservableObject
{
    public string Key { get; } = key;

    /// <summary>The page's one selection across the groups.</summary>
    public IRowSelection Selection { get; } = selection;

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>Not the first group: a gap above it (<c>Inset.ListGroupGap</c>), as between the pull request groups.</summary>
    [ObservableProperty]
    public partial bool HasGapAbove { get; set; }

    public RowGroup<MergeQueueRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    public partial string Count { get; set; } = "0";

    /// <summary>A queue known from earlier that holds nothing now: its header stays, with <see cref="MergeQueueRules.QueueEmptyText"/>.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>The empty group's line: <see cref="MergeQueueRules.QueueEmptyText"/> or <see cref="MergeQueueRules.QueueNotSeenText"/>.</summary>
    [ObservableProperty]
    public partial string EmptyText { get; set; } = MergeQueueRules.QueueEmptyText;

    /// <summary>Stops showing the empty queue until a pull request joins it (and, when it was chosen, shows all queues).</summary>
    [RelayCommand]
    private void Forget() => forget?.Invoke(Key);
}
