using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.PullRequests;

/// <summary>Which buttons the pane's row has in each state, what their menus and More hold, and that no action is lost.</summary>
[TestExecutor<DedicatedThreadExecutor>]
public class PullRequestPaneTopTests
{
    // What the pane offers elsewhere than in its row: in a thread, or the tag line's own button.
    private static readonly string[] _elsewhere =
        [PullRequestActions.Tags.Name, PullRequestActions.Reply.Name, PullRequestActions.ResolveThread.Name, PullRequestActions.ReactivateThread.Name, PullRequestActions.ExpandThread.Name];

    [Test]
    public async Task Each_state_has_its_buttons_and_no_action_is_lost()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var theirs = Snapshot.Sample();
        var mine = Snapshot.Sample(mine: true);
        (string Case, PullRequestSnapshot Pr, string Row, string More)[] cases =
        [
            ("to review", theirs, "vote* autocomplete comment", "flag copy open"),
            ("voted", theirs with { MyVote = 10 }, "given autocomplete comment", "flag copy open"),
            ("auto-complete on", theirs with { AutoCompleteSetBy = "Noor Sample" }, "vote* on comment", "flag copy open"),
            ("mine", mine, "autocomplete vote comment", "mark-draft flag copy open"),
            ("mine, on", mine with { AutoCompleteSetBy = "Alex Example" }, "on vote comment", "mark-draft flag copy open"),
            ("my draft", mine with { IsDraft = true }, "publish vote- autocomplete comment", "flag copy open"),
            ("their draft", theirs with { IsDraft = true }, "publish vote- autocomplete comment", "flag copy open"),
            ("abandoned", mine with { State = PullRequestState.Abandoned }, "reactivate", "copy open"),
            ("completed", mine with { State = PullRequestState.Completed, MyVote = 10, AutoCompleteSetBy = "Alex Example" }, "", "new-tag copy open"),
        ];

        var offered = new HashSet<string>();
        foreach (var (name, pr, row, more) in cases)
        {
            var top = Show(panel, pr);

            await Assert.That(Row(top)).IsEqualTo(row).Because(name);
            await Assert.That(string.Join(' ', top.More.Where(e => e.Name != CopyActions.LinkName && e.Name != PullRequestActions.SendToClaude).Select(e => e.Name == CopyActions.IdName ? "copy" : e.Name)))
                .IsEqualTo(more.Replace("mark-draft", PullRequestActions.MarkAsDraft.Name, StringComparison.Ordinal)).Because(name);
            offered.UnionWith(Names(top));
        }

        Show(panel, theirs with { Reviewers = [new ReviewerSnapshot("Alex Example", 0, false, false, true) { IsFlagged = true }] });
        offered.Add(PullRequestActions.RemoveFlag.Name);
        await Assert.That(PullRequestActions.All.Select(a => a.Name).Except(offered).Except(_elsewhere)).IsEmpty();
    }

    [Test]
    public async Task The_vote_button_says_my_vote_and_its_menu_ticks_it_with_reset_last()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);

        var none = Show(panel, Snapshot.Sample());
        await Assert.That(none.Votes.Select(v => v.Name!)).IsEquivalentTo(PullRequestActions.All.Skip(2).Take(4).Select(a => a.Name), CollectionOrdering.Matching);
        await Assert.That(none.Votes.Any(v => v.IsCurrent)).IsFalse();

        foreach (var (vote, text, index) in new[] { (10, "Approved", 0), (5, "Approved with suggestions", 1), (-5, "You wait for the author", 2), (-10, "You rejected", 3) })
        {
            var top = Show(panel, Snapshot.Sample() with { MyVote = vote });

            await Assert.That(top.GivenVoteText).IsEqualTo(text);
            await Assert.That(top.Votes.Select(v => v.IsCurrent)).IsEquivalentTo([.. Enumerable.Range(0, 5).Select(i => i == index)], CollectionOrdering.Matching);
            await Assert.That((top.Votes[index].CanRun, top.Votes[index].Reason)).IsEqualTo((false, ""));
            await Assert.That((top.Votes[4].Name, top.Votes[4].StartsGroup, top.Votes[4].CanRun)).IsEqualTo((PullRequestActions.ResetVote.Name, true, true));
        }
    }

    [Test]
    public async Task Auto_complete_on_says_who_set_it_and_how_and_can_be_cancelled()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);

        var top = Show(panel, Snapshot.Sample(mine: true) with
        {
            AutoCompleteSetBy = "Noor Sample",
            Completion = new CompletionSettings(PullRequestMergeStrategy.Squash, true, true),
        });

        await Assert.That(top.AutoCompleteOn.Select(e => (e.Text, e.CanRun))).IsEquivalentTo(
            [("Auto-complete set by Noor Sample (Squash commit)", false), (PullRequestActions.CancelAutoComplete.Label, true)], CollectionOrdering.Matching);
        await Assert.That(PullRequestPresenter.AutoCompleteLine("Noor Sample", null)).IsEqualTo("Auto-complete set by Noor Sample");
    }

    [Test]
    public async Task The_note_is_on_my_own_only_and_says_only_what_is_known()
    {
        var mine = Snapshot.Sample(mine: true);
        VotePolicy[] own = [new(VotePolicyKind.Minimum, 1, CreatorCounts: false, BlocksLastPusher: false, EveryPush: false, IsMet: false)];
        var queued = mine with { AutoCompleteSetBy = "Alex Example", VotePolicies = own, MergeQueue = SampleMergeQueue.Read("Car 2: inspection under way") };

        await Assert.That(PullRequestPresenter.OwnNote(queued)).IsEqualTo("2nd in the merge queue");
        await Assert.That(PullRequestPresenter.OwnNote(mine with { VotePolicies = own })).IsEqualTo("your own vote does not count here");
        await Assert.That(PullRequestPresenter.OwnNote(mine with { VotePolicies = [own[0] with { CreatorCounts = true }, own[0] with { Kind = VotePolicyKind.Included, AsksMe = true }] }))
            .IsEqualTo("your own vote does not count for the added reviewers");
        await Assert.That(PullRequestPresenter.OwnNote(mine with { VotePolicies = [own[0] with { CreatorCounts = null }] })).IsNull();
        await Assert.That(PullRequestPresenter.OwnNote(mine)).IsNull();
        await Assert.That(PullRequestPresenter.OwnNote(queued with { CreatedByMe = false })).IsNull();
        await Assert.That(PullRequestPresenter.OwnNote(queued with { IsDraft = true })).IsNull();
    }

    [Test]
    public async Task The_time_stands_out_when_the_pane_is_older_than_its_list_or_a_read_failed()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        var read = new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);
        var row = new PullRequestRowViewModel(42);
        row.Update(Snapshot.Sample(), read);
        row.RecordFetch(read);
        var host = new Host(fixtures.Connection) { Last = (read + DevOpsDeck.App.Shared.Panes.PaneAttention.OldAfter, false) };
        using var detail = new PullRequestDetailViewModel(host, test.Services.Actions, test.Launcher, test.Services.Clipboard, () => [row], test.Services.Settings);
        detail.Selected = row;
        await detail.AllLoaded;
        var told = 0;
        detail.Top.PropertyChanged += (_, _) => told++;

        await Assert.That(detail.Top.IsReadOld).IsFalse();
        host.Last = (read + DevOpsDeck.App.Shared.Panes.PaneAttention.OldAfter + TimeSpan.FromSeconds(1), false);
        await Assert.That(detail.Top.IsReadOld).IsTrue();

        // Its own read catches up, and the pane is told.
        row.RecordFetch(host.Last.At);
        await Assert.That((detail.Top.IsReadOld, told > 0)).IsEqualTo((false, true));

        host.Last = (read, true);
        await Assert.That(detail.Top.IsReadOld).IsTrue();

        // A closed one is not read again: its time is right however old it is.
        row.Update(Snapshot.Sample() with { State = PullRequestState.Completed }, read);
        await Assert.That(detail.Top.IsReadOld).IsFalse();
    }

    [Test]
    public async Task A_list_that_could_not_be_read_tells_the_pane()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = await OpenAsync(fixtures, test);
        var row = panel.Detail.Selected!;
        var told = false;
        panel.Detail.Top.PropertyChanged += (_, _) => told |= panel.Lists.LastRead(row).Failed;
        fixtures.Capture.Status = (_, uri) => uri.Contains("/pullrequests", StringComparison.OrdinalIgnoreCase) ? System.Net.HttpStatusCode.InternalServerError : null;

        panel.Lists.RefreshNow();

        await Wait.UntilAsync(() => told);
        await Assert.That(panel.Detail.Top.IsReadOld).IsTrue();
    }

    private static async Task<PullRequestPanel> OpenAsync(DefaultFixtures fixtures, TestServices test)
    {
        var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: false);
        await panel.WhenLoadedAsync();
        panel.Detail.Selected = panel.NeedsMyReview.First();
        await panel.Detail.AllLoaded;
        return panel;
    }

    private static PullRequestPaneTop Show(PullRequestPanel panel, PullRequestSnapshot pr)
    {
        var row = panel.Detail.Selected!;
        row.Update(pr with { Id = row.Id }, pr.CreatedAt!.Value);
        return panel.Detail.Top;
    }

    // The row as the view lays it out: * coloured, - off.
    private static string Row(PullRequestPaneTop top) => string.Join(' ', new[]
    {
        top.OffersReactivate ? "reactivate" : null,
        top.OffersPublish ? "publish" : null,
        top.OffersOwnAutoComplete ? "autocomplete" : null,
        top.OffersOwnAutoCompleteOn ? "on" : null,
        top.OffersVote ? "vote" + (top.IsApprovePrimary ? "*" : top.CanVoteNow ? "" : "-") : null,
        top.OffersGivenVote ? "given" : null,
        top.OffersAutoComplete ? "autocomplete" : null,
        top.OffersAutoCompleteOn ? "on" : null,
        top.OffersComment ? "comment" : null,
    }.OfType<string>());

    private static IEnumerable<string> Names(PullRequestPaneTop top) =>
        ((IEnumerable<string?>)
        [
            top.OffersReactivate ? PullRequestActions.Reactivate.Name : null,
            top.OffersPublish ? PullRequestActions.Publish.Name : null,
            top.OffersOwnAutoComplete || top.OffersAutoComplete ? PullRequestActions.SetAutoComplete.Name : null,
            top.OffersComment ? PullRequestActions.NewComment.Name : null,
            .. top.OffersVote || top.OffersGivenVote ? top.Votes.Select(v => v.Name) : [],
            .. top.OffersOwnAutoCompleteOn || top.OffersAutoCompleteOn ? top.AutoCompleteOn.Select(v => v.Name) : [],
            .. top.More.Select(v => v.Name),
        ]).OfType<string>();

    private sealed class Host(ActiveConnection connection) : IPullRequestDetailHost
    {
        public (DateTimeOffset? At, bool Failed) Last { get; set; }

        public ActiveConnection Connection => connection;

        public DateTimeOffset Now => new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

        public PullRequestSnapshot? Find(int id) => null;

        public (DateTimeOffset? At, bool Failed) LastRead(PullRequestRowViewModel row) => Last;

        public void RefreshFor(PullRequestRowViewModel row)
        {
        }
    }
}
