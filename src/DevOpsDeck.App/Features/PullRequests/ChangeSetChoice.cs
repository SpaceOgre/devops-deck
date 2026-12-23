using CommunityToolkit.Mvvm.ComponentModel;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>One entry of the Files tab's drop-down: "All changes" or "Since my last review". Kept and updated in place.</summary>
public sealed partial class ChangeSetChoice : ObservableObject
{
    public ChangeSetChoice(bool sinceReview, string label)
    {
        SinceReview = sinceReview;
        Label = label;
    }

    public bool SinceReview { get; }

    public string Label { get; }

    /// <summary>The age of the review, or why the choice is off.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail), nameof(ClosedText))]
    public partial string? Detail { get; set; }

    public bool HasDetail => Detail is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClosedText))]
    public partial bool IsEnabled { get; set; } = true;

    /// <summary>The closed drop-down's one line: <c>Since my last review · 25m ago</c>.</summary>
    public string ClosedText => SinceReview && IsEnabled && Detail is not null ? $"{Label} · {Detail}" : Label;

    public override string ToString() => Label;
}
