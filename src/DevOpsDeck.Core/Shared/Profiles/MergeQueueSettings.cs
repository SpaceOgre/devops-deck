using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// The team's merge queue, as the profile describes it (<c>mergeQueue</c>): the status it posts on a pull request, how to
/// read that status's texts, and what the queue does that Azure DevOps does not say. The app knows no queue's words of its
/// own, so it says only what is stated here.
/// </summary>
/// <param name="StatusContext">The pull request status the queue posts, <c>genre/name</c>: <c>release-train/position</c>.</param>
/// <param name="PriorityLabel">The label that puts a pull request first.</param>
/// <param name="RunTag">The build tag of the runs the queue starts; without one no run is said to be the queue's.</param>
/// <param name="JoinedBy">What puts a pull request in the queue: <see cref="AutoComplete"/>, or null when the team does not say.</param>
/// <param name="PriorityNote">A sentence on when the priority label counts, shown after it is added or removed.</param>
/// <param name="JoinNote">A sentence on where and when a pull request joins, shown where auto-complete is set or cancelled.</param>
/// <param name="WaitingActivity">An expression for the activities of a placed pull request that still waits (the waiting colour).</param>
/// <param name="Statuses">What each of the queue's statuses means; the first that fits counts. None: every status is shown as posted.</param>
public sealed record MergeQueueSettings(
    string? StatusContext,
    string? PriorityLabel,
    string? RunTag = null,
    string? JoinedBy = null,
    string? PriorityNote = null,
    string? JoinNote = null,
    string? WaitingActivity = null,
    IReadOnlyList<MergeQueueStatusEntry>? Statuses = null)
{
    /// <summary>The one value of <see cref="JoinedBy"/>: setting auto-complete on a published pull request.</summary>
    public const string AutoComplete = "autoComplete";

    /// <summary>Whether the profile says that auto-complete puts a pull request in the queue.</summary>
    [JsonIgnore]
    public bool IsJoinedByAutoComplete => string.Equals(JoinedBy, AutoComplete, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the profile says what any of the queue's statuses means.</summary>
    [JsonIgnore]
    public bool DescribesStatuses => Statuses is { Count: > 0 };
}

/// <summary>What one kind of the queue's statuses means. It fits by its text, its state or both.</summary>
/// <param name="Means"><c>placed</c>, <c>waiting</c>, <c>left</c> or <c>removed</c> (<see cref="MergeQueueExpression.Meanings"/>).</param>
/// <param name="Text">
/// An expression the status's text must match (<see cref="MergeQueueExpression"/>), with the named parts
/// <see cref="MergeQueueExpression.Parts"/>; <c>placed</c> needs <c>place</c>.
/// </param>
/// <param name="State">The state it must have: <c>pending</c>, <c>succeeded</c> or <c>failed</c> (error too).</param>
public sealed record MergeQueueStatusEntry(string? Means, string? Text = null, string? State = null);
