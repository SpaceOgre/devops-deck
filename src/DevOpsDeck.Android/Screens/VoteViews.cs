using Avalonia.Controls;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Writing;
using DevOpsDeck.PhoneUi.Controls;

namespace DevOpsDeck.PhoneUi.Screens;

/// <summary>The icon of each vote, in the colour of its status: the sheet's rows and the pull request's button.</summary>
internal static class VoteSign
{
    /// <summary>For the number Azure DevOps has, read as <see cref="PullRequestRules.DescribeVote"/> reads it.</summary>
    internal static Viewbox Of(int vote) => Of(vote switch
    {
        >= PullRequestRules.Approved => PullRequestVote.Approve,
        >= PullRequestRules.ApprovedWithSuggestions => PullRequestVote.ApproveWithSuggestions,
        <= PullRequestRules.Rejected => PullRequestVote.Reject,
        <= PullRequestRules.WaitingForAuthor => PullRequestVote.WaitForAuthor,
        _ => PullRequestVote.Reset,
    });

    internal static Viewbox Of(PullRequestVote vote)
    {
        var status = $"Status.{PullRequestPresenter.VoteStatus((int)vote)}.Foreground";
        var (icon, colour) = vote switch
        {
            PullRequestVote.Approve => ("Icon.Succeeded", status),
            PullRequestVote.ApproveWithSuggestions => ("Icon.Comment", status),
            PullRequestVote.WaitForAuthor => ("Icon.Waiting", status),
            PullRequestVote.Reject => ("Icon.Failed", status),
            PullRequestVote.Reset => ("Icon.Undo", "Text.Muted"),
        };
        return Ui.Icon(icon, Sizes.BarIcon, colour);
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
        }, VoteSign.Of(vote));
    }
}

/// <summary>The question before a vote.</summary>
internal sealed class VoteAskView : PullRequestAskView<VoteQuestion, PullRequestVote>
{
    internal VoteAskView(Shell shell, PullRequestVotes votes, VoteQuestion question)
        : base(shell, votes, question)
    {
        AddWords(question.Words);
        AddNote(question.Note);
        AddNote(question.Merges);
        Draw();
    }

    protected override bool IsDanger => Question.Vote == PullRequestVote.Reject;

    internal override bool IsOf(Screen screen) => screen is VoteAskSheet { Question: var question } && question == Question;
}
