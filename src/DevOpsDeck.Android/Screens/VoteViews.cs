using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The buttons under a pull request that vote on it.</summary>
internal static class VoteButtons
{
    /// <summary>What <see cref="Build"/> draws from; null for no buttons: the switch is off, or it is closed or a draft.</summary>
    internal static object?[]? Of(PhoneSession session, PullRequestPage page)
    {
        if (!session.Votes.IsOn || page.Details.Value is not { Snapshot: { State: PullRequestState.Active, IsDraft: false } pr })
        {
            return null;
        }

        var approve = session.Votes.Check(page, PullRequestVote.Approve);
        var isAnyOn = Enum.GetValues<PullRequestVote>().Any(v => session.Votes.Check(page, v).CanRun);
        var words = session.Votes.WordsOf(page.Id) ?? (isAnyOn || page.IsReadingComments ? null : approve.Reason);
        return [approve.CanRun, isAnyOn, words, pr.MyVote ?? PullRequestRules.NoVote, pr.CreatedByMe];
    }

    internal static Control Build(Shell shell, PhoneSession session, PullRequestPage page)
    {
        var from = Of(session, page)!;
        var (canApprove, isAnyOn, words, mine, isOwn) = ((bool)from[0]!, (bool)from[1]!, (string?)from[2], (int)from[3]!, (bool)from[4]!);
        void Choose() => shell.Navigation.Push(new VoteSheet(page.Id));
        void Approve() => _ = session.Votes.TapAsync(page, PullRequestVote.Approve);

        Control buttons;
        if (mine != PullRequestRules.NoVote)
        {
            // What I said stays in sight; another vote is one tap away.
            var given = Ui.Secondary($"Your vote: {PullRequestRules.DescribeVote(mine).ToLowerInvariant()}", Choose, icon: "Icon.ChevronDown");
            given.IsEnabled = isAnyOn;
            given.HorizontalAlignment = HorizontalAlignment.Stretch;
            buttons = given;
        }
        else
        {
            var approve = isOwn ? Ui.Secondary("Approve", Approve) : Ui.Primary("Approve", Approve, canApprove);
            approve.IsEnabled = canApprove;
            approve.HorizontalAlignment = HorizontalAlignment.Stretch;
            var other = Ui.Secondary(string.Empty, Choose);
            other.Content = Ui.Icon("Icon.ChevronDown", colour: "Text.Primary");
            other.MinWidth = Sizes.Touch;
            other.IsEnabled = isAnyOn;
            other.VerticalAlignment = VerticalAlignment.Stretch;
            AutomationProperties.SetName(other, "Other votes");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Sizes.Gap };
            row.Children.Add(approve);
            row.Children.Add(other.At(column: 1));
            buttons = row;
        }

        var foot = Ui.Column(Sizes.Gap, buttons);
        if (words is not null)
        {
            var said = Ui.Small(words, "Text.Secondary");
            AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
            foot.Children.Insert(0, said);
        }

        return Ui.Padded(foot, Sizes.Gap);
    }
}

/// <summary>The five votes, with the one that is given.</summary>
internal sealed class VoteSheetView : SheetView
{
    private static readonly (PullRequestVote Vote, string Name)[] _votes =
    [
        (PullRequestVote.Approve, "Approve"),
        (PullRequestVote.ApproveWithSuggestions, "Approve with suggestions"),
        (PullRequestVote.WaitForAuthor, "Wait for the author"),
        (PullRequestVote.Reject, "Reject"),
        (PullRequestVote.Reset, "Reset my vote"),
    ];

    private readonly PullRequestPage _page;
    private readonly PullRequestVotes _voting;

    internal VoteSheetView(Shell shell, PhoneSession session, int id)
        : base(shell, $"Your vote on !{id}")
    {
        (_page, _voting) = (session.PullRequest(id), session.Votes);
        _page.Changed += Draw;
        _voting.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is VoteSheet { Id: var id } && id == _page.Id;

    internal override void Closed()
    {
        _page.Changed -= Draw;
        _voting.Changed -= Draw;
    }

    private void Draw()
    {
        if (!_votes.Any(v => _voting.Check(_page, v.Vote).CanRun))
        {
            Fill(Rows, Line(_voting.Check(_page, PullRequestVote.Approve).Reason ?? "You cannot vote now."));
            return;
        }

        var mine = _page.Details.Value?.Snapshot.MyVote ?? PullRequestRules.NoVote;
        Fill(Rows, [.. _votes.Select(v => Row(v.Vote, v.Name, mine))]);
    }

    private Control Row(PullRequestVote vote, string name, int mine)
    {
        var isNone = vote == PullRequestVote.Reset && mine == PullRequestRules.NoVote;
        return Choice(name, isNone ? "Not voted" : null, vote != PullRequestVote.Reset && (int)vote == mine, () =>
        {
            Close();
            if (_voting.Check(_page, vote).CanRun)
            {
                _ = _voting.TapAsync(_page, vote);
            }
        });
    }
}

/// <summary>The question before a vote.</summary>
internal sealed class VoteAskView : SheetView
{
    private readonly PullRequestVotes _votes;
    private readonly VoteQuestion _question;

    internal VoteAskView(Shell shell, PullRequestVotes votes, VoteQuestion question)
        : base(shell, question.Title)
    {
        (_votes, _question) = (votes, question);
        Rows.Children.Add(Ui.Padded(Ui.Column(Sizes.IconGap, Ui.Text(question.Subject, bold: true), Ui.Text(question.Words)), Sizes.Gap));
        foreach (var note in new[] { question.Note, question.Merges }.OfType<VoteNote>())
        {
            Rows.Children.Add(RunRows.Box(note.Title, [Ui.Small(note.Text, "Text.Secondary")], StatusKind.Waiting));
        }

        _votes.Changed += Draw;
        Draw();
    }

    internal override bool IsOf(Screen screen) => screen is VoteAskSheet { Question: var question } && question == _question;

    internal override void Closed() => _votes.Changed -= Draw;

    // The sheet closes when it is not asked any more: a yes makes it that.
    private void Draw() => Foot.Child = Part("foot", [_question.Problem, _votes.IsBusy], () =>
    {
        var cancel = Ui.Secondary("Cancel", Close);
        cancel.HorizontalAlignment = HorizontalAlignment.Stretch;
        var foot = Ui.Column(Sizes.Gap,
            Ui.Primary(_question.Confirm, () => _ = _votes.ConfirmAsync(_question, AskAsync), !_votes.IsBusy,
                _question.AsksWho ? "Icon.Phone.Fingerprint" : null, isDanger: _question.Vote == PullRequestVote.Reject), cancel);
        if (_question.Problem is { } problem)
        {
            var said = Ui.Small(problem, "Status.Failed.Foreground");
            AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
            foot.Children.Insert(0, said);
        }

        return Ui.Padded(foot, Sizes.IconGap, Sizes.IconGap);
    });

    private static Task<bool> AskAsync(VoteQuestion question) =>
        MainActivity.Current is { } activity && Fingerprint.IsPossible(activity) ? Fingerprint.AskAsync(activity, question.PromptTitle, question.PromptText) : Task.FromResult(false);
}

/// <summary>Why a vote was not sent: the pull request is not as it was shown.</summary>
internal sealed class VoteStoppedView : SheetView
{
    private readonly VoteStop _stop;

    internal VoteStoppedView(Shell shell, PhoneSession session, VoteStop stop)
        : base(shell, stop.Title)
    {
        _stop = stop;
        Fill(Rows, Ui.Padded(Ui.Text(stop.Text), Sizes.Gap));
        var see = Ui.Primary(stop.HasNewChanges ? "See what is new" : "Read it again", () =>
        {
            Close();
            if (stop.HasNewChanges && shell.Navigation.Top is PullRequestScreen { Id: var id } shown && id == stop.Id)
            {
                shell.Navigation.Replace(shown with { Tab = PullRequestTab.Files });
            }

            _ = session.PullRequest(stop.Id).RefreshAsync();
        });
        var close = Ui.Secondary("Close", Close);
        close.HorizontalAlignment = HorizontalAlignment.Stretch;
        Foot.Child = Ui.Padded(Ui.Column(Sizes.Gap, see, close), Sizes.IconGap, Sizes.IconGap);
    }

    internal override bool IsOf(Screen screen) => screen is VoteStoppedSheet { Stop: var stop } && stop == _stop;
}
