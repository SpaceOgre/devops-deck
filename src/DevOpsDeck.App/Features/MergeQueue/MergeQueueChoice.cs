using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Features.MergeQueue;

/// <summary>
/// One entry of the page's queue choice: All queues, or one queue. Its text keeps the count of what is queued in it, so a
/// queue that is not shown still says what it holds.
/// </summary>
/// <param name="name">The queue; null: All queues.</param>
public sealed partial class MergeQueueChoice(MergeQueueName? name) : ObservableObject
{
    /// <summary>The queue, or null for All queues.</summary>
    public MergeQueueName? Name { get; } = name;

    /// <summary>The key it is matched by: the queue's, or empty for All queues.</summary>
    public string Key => Name?.Key ?? string.Empty;

    /// <summary><c>All queues · 8</c>, <c>orders-api → main · 4</c>.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>How many pull requests are queued in it (in all of them, for All queues).</summary>
    [ObservableProperty]
    public partial int Count { get; set; }

    /// <summary>Sets the count and the text.</summary>
    public void SetCount(int count)
    {
        Count = count;
        Text = $"{Name?.Key ?? "All queues"} · {count.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    }
}
