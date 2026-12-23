using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>
/// Invented panes for <see cref="DetailPaneSamples"/>: what a pull request's, a work item's and a run's pane say and offer.
/// Nothing it offers does anything.
/// </summary>
public sealed class DetailPaneSamplesViewModel
{
    private static readonly RelayCommand _nothing = new(() => { });

    public DetailPaneSamplesViewModel()
    {
        Votes =
        [
            MenuEntry.For(Approve) with { Status = StatusKind.Succeeded },
            MenuEntry.For(Act("approve-suggestions", "Approve with suggestions", "S")) with { Status = StatusKind.Succeeded },
            MenuEntry.For(Act("wait", "Wait for the author", "W")) with { Status = StatusKind.Waiting },
            MenuEntry.For(Act("reject", "Reject", "X")) with { Status = StatusKind.Failed },
        ];
        GivenVotes =
        [
            Votes[0] with { IsCurrent = true },
            .. Votes.Skip(1),
            MenuEntry.For(Act("reset", "Reset my vote", "U", "Icon.Undo")) with { StartsGroup = true },
        ];
    }

    public PersonKey Person { get; } = new("sample-alex", "Alex Example");

    public BoundAction Approve { get; } = Act("approve", "Approve", "A");

    public BoundAction AutoComplete { get; } = Act("autocomplete", "Set auto-complete", "C");

    public BoundAction Comment { get; } = Act("new-comment", "Comment", "N");

    public BoundAction Publish { get; } = Act("publish", "Publish", "P");

    public BoundAction ApproveDraft { get; } = Act("approve", "Approve", "A", reason: "A draft takes no votes");

    public BoundAction AutoCompleteDraft { get; } = Act("autocomplete", "Set auto-complete", "C", reason: "Publish the draft first");

    public BoundAction NextState { get; } = Act("next-state", "Next: Done", "T");

    public BoundAction MoveToSprint { get; } = Act("move-to-sprint", "Move to sprint", "S");

    public BoundAction Rerun { get; } = Act("rerun-failed", "Rerun failed jobs", "R");

    public BoundAction RunNew { get; } = Act("run-new", "Run new…", "Shift+R");

    public IReadOnlyList<MenuEntry> Votes { get; }

    public IReadOnlyList<MenuEntry> GivenVotes { get; }

    public IReadOnlyList<MenuEntry> AutoCompleteOn { get; } =
    [
        new("Set by Alex Example, squash merge"),
        MenuEntry.For(Act("cancel-autocomplete", "Cancel auto-complete", "Shift+C", "Icon.Close")) with { StartsGroup = true },
    ];

    public IReadOnlyList<MenuEntry> States { get; } =
    [
        new("New", _nothing) { Colour = new HexColour(0xB2, 0xB2, 0xB2) },
        new("In review by the whole platform group", _nothing) { Colour = new HexColour(0xF2, 0xA4, 0x3A), IsCurrent = true },
        new("Done", _nothing) { Colour = new HexColour(0x33, 0x99, 0x33) },
    ];

    /// <summary>In another order than More shows them.</summary>
    public IReadOnlyList<MenuEntry> PullRequestMore { get; } =
    [
        MenuEntry.For(Act(MenuEntry.OpenAction, "Open in browser", "O", "Icon.External")),
        MenuEntry.For(Act(CopyActions.LinkName, "Copy link", CopyActions.LinkShortcut, "Icon.Copy")),
        MenuEntry.For(Act(CopyActions.IdName, "Copy id", CopyActions.IdShortcut, "Icon.Copy")),
        MenuEntry.For(Act("flag", "Flag for my attention", "G", "Icon.Flag")),
        MenuEntry.For(Act("mark-draft", "Mark as draft", "D", reason: "Only its author can")),
    ];

    public IReadOnlyList<MenuEntry> OpenMore => MenuEntry.More([MenuEntry.For(Comment)], PullRequestMore);

    private static BoundAction Act(string name, string label, string key, string? icon = null, string? reason = null) =>
        new(
            new ActionDescriptor(name, $"Sample: {label}", label, key) { Icon = icon },
            () => reason is null ? ActionAvailability.Available : ActionAvailability.Unavailable(reason),
            () => Task.CompletedTask);
}
