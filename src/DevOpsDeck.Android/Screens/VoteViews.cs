using Avalonia.Controls;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.PullRequests;
using DevOpsDeck.Phone.Writing;

namespace DevOpsDeck.PhoneUi.Screens;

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
