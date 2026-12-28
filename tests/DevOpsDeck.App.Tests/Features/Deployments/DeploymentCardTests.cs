using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using TUnit.Assertions.Enums;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// What a deploy target's card says (<see cref="DeploymentCard"/>): a build by its day, whose approval is waited for, that
/// nothing on its way is hidden by a failure or a rejection, that what was not read is never "not deployed", the share of
/// the run's stages, the app's word, the columns and the keys among the cards.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeploymentCardTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);
    private static readonly DeployTarget _live = new("site", "Live", [20], "live", Source: DeploySource.Branch);
    private static readonly Guid _approval = Guid.Parse("5a3c1e00-0000-4000-8000-00000000d101");

    private static ConnectionProfile Profile(params DeployTarget[] targets) => new(
        Environments: [new EnvironmentSettings("Trial"), new EnvironmentSettings("Live", Production: true)],
        Deployments: new DeploymentSettings(targets));

    private static DeployRunSnapshot Run(int id, int daysAgo, DeployStageState state, DeployStop? stop = null, string commit = "0123456") =>
        new(
            id, 20, "site ship", $"run {id}",
            state is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting ? RunState.Running : RunState.Completed,
            "refs/heads/main", commit.PadRight(40, '0'), _now.AddDays(-daysAgo).AddMinutes(id % 100), null, null, [], new Dictionary<string, string>(), "Robin Sample",
            Stages:
            [
                new DeployStageSnapshot("build", "Build", DeployStageState.Succeeded, _now.AddDays(-daysAgo), _now.AddDays(-daysAgo), 1, null),
                new DeployStageSnapshot(
                    "live", "Live", state, _now.AddDays(-daysAgo),
                    state is DeployStageState.Running or DeployStageState.Queued or DeployStageState.Waiting ? null : _now.AddDays(-daysAgo).AddHours(1),
                    1, state == DeployStageState.Waiting ? _approval : null, stop),
            ]);

    private static TargetDeployments State(params DeployRunSnapshot[] runs) =>
        DeploymentRules.StateOf(_live, new DeploymentList(runs, [], DeploymentList.CurrentVersion), Profile(_live));

    private static DeploymentCard Card(TargetDeployments target, ApprovalWaitsFor whose = ApprovalWaitsFor.NotKnown, bool isRead = true) =>
        DeploymentCard.Of(target, _now, _ => whose, isRead);

    private static string[] Lines(DeploymentCard card) => [.. card.Lines.Select(l => l.IsNote ? l.Text : $"{l.Label} {l.Text}")];

    [Test]
    public async Task A_build_without_a_version_is_named_by_its_branch_and_day_and_a_calm_target_has_no_lines()
    {
        var card = Card(State(Run(1, 3, DeployStageState.Succeeded)));

        await Assert.That(card.Version).IsEqualTo("main, 11 Dec");
        await Assert.That(card.HasLines).IsFalse();
        await Assert.That(card.IsWaiting).IsFalse();
        await Assert.That(card.HasShare).IsFalse();
        await Assert.That(Card(State(Run(1, 400, DeployStageState.Succeeded))).Version).IsEqualTo("main, 9 Nov 2025");
    }

    [Test]
    public async Task Two_builds_of_one_day_are_told_apart_by_their_commits()
    {
        var card = Card(State(Run(1, 3, DeployStageState.Succeeded), Run(2, 0, DeployStageState.Queued, commit: "aaaaaaa"), Run(3, 0, DeployStageState.Running, commit: "bbbbbbb"), Run(4, 0, DeployStageState.Failed, commit: "ccccccc")));

        await Assert.That(card.Version).IsEqualTo("main, 11 Dec");
        await Assert.That(card.Lines[0].Label).IsEqualTo("main @ bbbbbbb");
        await Assert.That(card.Lines[1].Label).IsEqualTo("main @ ccccccc");
    }

    [Test]
    [Arguments(DeployStageState.Running, ApprovalWaitsFor.NotKnown, "is deploying", BadgeTone.Running)]
    [Arguments(DeployStageState.Waiting, ApprovalWaitsFor.Me, "waits for you", BadgeTone.Waiting)]
    [Arguments(DeployStageState.Waiting, ApprovalWaitsFor.Others, "waits for others", BadgeTone.Waiting)]
    [Arguments(DeployStageState.Waiting, ApprovalWaitsFor.NotKnown, "waits for approval", BadgeTone.Waiting)]
    public async Task A_failure_or_rejection_never_hides_what_runs_or_waits(DeployStageState state, ApprovalWaitsFor whose, string says, BadgeTone tone)
    {
        foreach (var (stop, wrong) in new (DeployStop?, string)[] { (null, "failed"), (DeployStop.Rejected, "was rejected") })
        {
            // Whichever of the two was queued first.
            foreach (var (going, over) in new[] { (1, 0), (0, 1) })
            {
                var card = Card(State(Run(1, 5, DeployStageState.Succeeded), Run(2, going, state, commit: "aaaaaaa"), Run(3, over, DeployStageState.Failed, stop, "bbbbbbb")), whose);

                await Assert.That(card.Lines[0].Text).IsEqualTo(says);
                await Assert.That(card.Lines[0].Tone).IsEqualTo(tone);
                await Assert.That(card.IsWaiting).IsEqualTo(state == DeployStageState.Waiting);
                await Assert.That(Lines(card)).Contains(l => l.EndsWith(wrong, StringComparison.Ordinal));
            }
        }
    }

    [Test]
    [Arguments(null, "main, 13 Dec failed", "main, 14 Dec is queued")]
    [Arguments(DeployStop.TimedOut, "main, 13 Dec approval timed out", "main, 14 Dec is queued")]
    [Arguments(DeployStop.Rejected, "main, 14 Dec is queued", "main, 13 Dec was rejected")]
    public async Task What_is_queued_comes_after_a_failure_and_before_a_rejection(DeployStop? stop, string first, string second)
    {
        var card = Card(State(Run(1, 5, DeployStageState.Succeeded), Run(2, 1, DeployStageState.Failed, stop), Run(3, 0, DeployStageState.Queued)));

        await Assert.That(Lines(card)).IsEquivalentTo([first, second], CollectionOrdering.Matching);
    }

    [Test]
    public async Task What_runs_comes_before_what_waits_and_the_others_are_counted()
    {
        var card = Card(State(
            Run(1, 5, DeployStageState.Succeeded), Run(2, 2, DeployStageState.Running), Run(3, 1, DeployStageState.Waiting), Run(4, 0, DeployStageState.Queued), Run(5, 0, DeployStageState.Queued)));

        await Assert.That(Lines(card)).IsEquivalentTo(["main, 12 Dec is deploying", "1 more waits for approval, 2 more queued"], CollectionOrdering.Matching);
        await Assert.That(card.Share).IsEqualTo(0.5);
        await Assert.That(card.ShareText).IsEqualTo("1 of the run's 2 stages done");
    }

    [Test]
    public async Task A_run_that_waits_behind_a_newer_success_is_still_said()
    {
        var target = State(Run(1, 5, DeployStageState.Waiting), Run(2, 1, DeployStageState.Succeeded));

        await Assert.That(target.Superseded.Count + target.Incoming.Count).IsGreaterThan(0);
        await Assert.That(Lines(Card(target))).Contains(l => l.Contains("waits for approval", StringComparison.Ordinal));
    }

    [Test]
    public async Task An_approval_of_mine_is_said_whatever_leads_and_before_the_others()
    {
        var target = State(
            Run(1, 5, DeployStageState.Succeeded), Run(2, 2, DeployStageState.Running), Run(3, 1, DeployStageState.Waiting), Run(4, 1, DeployStageState.Waiting), Run(5, 0, DeployStageState.Queued));
        var (mine, others) = (Guid.NewGuid(), Guid.NewGuid());
        target = target with { Incoming = [.. target.Incoming.Select(d => d.RunId switch { 3 => d with { ApprovalId = mine }, 4 => d with { ApprovalId = others }, _ => d })] };

        var card = DeploymentCard.Of(target, _now, id => id == mine ? ApprovalWaitsFor.Me : ApprovalWaitsFor.Others);

        await Assert.That(Lines(card)).IsEquivalentTo(["main, 12 Dec is deploying", "1 more waits for you", "1 more waits for others, 1 more queued"], CollectionOrdering.Matching);
        await Assert.That(card.Lines.Select(l => l.Tone)).IsEquivalentTo([BadgeTone.Running, BadgeTone.Waiting, BadgeTone.Neutral], CollectionOrdering.Matching);
        await Assert.That(card.IsWaiting).IsTrue();
        await Assert.That(Lines(Card(target, ApprovalWaitsFor.Me))).Contains("2 more wait for you");

        await Assert.That(DeploymentCard.Doing([target])!.Text).IsEqualTo("Deploying to Live");
        await Assert.That(DeploymentCard.AlsoWaits([target])!.Text).IsEqualTo("1 waits for approval");
        await Assert.That(DeploymentCard.AlsoWaits([State(Run(1, 1, DeployStageState.Waiting))])).IsNull();
    }

    [Test]
    public async Task One_that_waits_after_a_newer_one_was_deployed_says_that_it_is_older()
    {
        var target = State(Run(1, 5, DeployStageState.Waiting), Run(2, 1, DeployStageState.Succeeded));

        // Without versions, only that it is superseded.
        var card = Card(target, ApprovalWaitsFor.Me);
        await Assert.That(Lines(card)).IsEquivalentTo(["main, 9 Dec waits for you", "superseded by main, 13 Dec"], CollectionOrdering.Matching);
        await Assert.That(card.IsWaiting).IsTrue();
        await Assert.That(DeploymentCard.Doing([target])!.Text).IsEqualTo("1 waits for approval");

        var older = target.Superseded[0].Deployment with { Label = "v2.7.0", Version = new VersionNumber(2, 7, 0) };
        var newer = target.Current! with { Label = "v2.8.0", Version = new VersionNumber(2, 8, 0) };
        var versions = target with { Now = new RunsThere(newer), Superseded = [new SupersededDeployment(older, newer)] };
        await Assert.That(Lines(Card(versions, ApprovalWaitsFor.Me))).IsEquivalentTo(["v2.7.0 waits for you", "older, superseded by v2.8.0"], CollectionOrdering.Matching);

        // Beside something on its way it is counted, never as the next one.
        var queued = versions with { Incoming = [newer with { RunId = 9, State = DeployStageState.Queued, Label = "v2.9.0", Version = new VersionNumber(2, 9, 0) }] };
        await Assert.That(Lines(Card(queued, ApprovalWaitsFor.Me))).IsEquivalentTo(["v2.9.0 is queued", "1 superseded waits for you"], CollectionOrdering.Matching);
        await Assert.That(Card(queued).IsWaiting).IsTrue();
    }

    [Test]
    public async Task The_parts_stand_with_the_deployment_they_are_of()
    {
        var target = State(Run(1, 5, DeployStageState.Succeeded), Run(2, 1, DeployStageState.Waiting), Run(3, 0, DeployStageState.Failed), Run(4, 2, DeployStageState.Queued));
        target = target with { Incoming = [.. target.Incoming.Select(d => d.State == DeployStageState.Waiting ? d with { OnlyParts = ["API"] } : d)] };

        await Assert.That(Lines(Card(target))).IsEquivalentTo(["main, 13 Dec waits for approval", "API only", "main, 14 Dec failed", "1 more queued"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task What_runs_and_what_comes_both_name_their_commit_when_built_the_same_day()
    {
        var card = Card(State(Run(1, 0, DeployStageState.Succeeded, commit: "aaaaaaa"), Run(2, 0, DeployStageState.Waiting, commit: "bbbbbbb")));

        await Assert.That(card.Version).IsEqualTo("main @ aaaaaaa");
        await Assert.That(card.Lines[0].Label).IsEqualTo("main @ bbbbbbb");
    }

    [Test]
    public async Task What_could_not_be_read_is_never_shown_as_not_deployed()
    {
        var unread = Run(7, 0, DeployStageState.Succeeded) with { Stages = null, TimelineError = "HTTP 500" };

        var alone = Card(State(unread));
        await Assert.That(alone.Version).IsEqualTo("not known");
        await Assert.That(alone.Since).IsEqualTo("1 run could not be read");

        var beside = Card(State(Run(1, 3, DeployStageState.Succeeded), unread));
        await Assert.That(beside.Version).IsEqualTo("main, 11 Dec");
        await Assert.That(Lines(beside)).IsEquivalentTo(["1 run could not be read"]);

        await Assert.That(Card(State()).Since).IsEqualTo("no deployment among the runs read");
        await Assert.That(Card(State(), isRead: false).Since).IsEqualTo("not read yet");
    }

    [Test]
    public async Task The_apps_word_says_the_most_pressing_thing_once()
    {
        TargetDeployments[] Of(params DeployStageState[] states) => [State([Run(1, 5, DeployStageState.Succeeded), .. states.Select((s, i) => Run(i + 2, 1, s))])];

        await Assert.That(DeploymentCard.Doing(Of())).IsNull();
        await Assert.That(DeploymentCard.Doing(Of(DeployStageState.Waiting, DeployStageState.Running))!.Text).IsEqualTo("Deploying to Live");
        await Assert.That(DeploymentCard.Doing(Of(DeployStageState.Waiting, DeployStageState.Queued))!.Text).IsEqualTo("1 waits for approval");
        await Assert.That(DeploymentCard.Doing(Of(DeployStageState.Failed))!.Text).IsEqualTo("Failed on Live");
        await Assert.That(DeploymentCard.Doing(Of(DeployStageState.Queued))!.Text).IsEqualTo("Queued for Live");
    }

    [Test]
    public async Task The_columns_are_the_profiles_environments_that_have_a_target()
    {
        var trial = _live with { Environment = "Trial" };

        await Assert.That(DeploymentCard.Columns(Profile(_live, trial))).IsEquivalentTo(["Trial", "Live"], CollectionOrdering.Matching);
        await Assert.That(DeploymentCard.Columns(Profile(_live with { Environment = "Elsewhere" }, _live))).IsEquivalentTo(["Live", "Elsewhere"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task The_cards_name_whose_approval_it_is_and_the_arrows_keep_the_column()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new DeploymentsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        DeploymentTargetRowViewModel Row(string key) => page.Targets.VisibleRows().Single(r => r.Key == key);
        string Selected() => page.Targets.Detail.Selected?.Key ?? "an approval";

        await Assert.That(Row("orders-api/Test").Card.Lines[0].Text).IsEqualTo("waits for you");
        await Assert.That(Row("orders-api/Prod").Card.Lines[0].Text).IsEqualTo("waits for others");

        // As rows, the arrows go one row on.
        page.StartAction("select-target:orders-api/Prod");
        page.MoveLine(1);
        await Assert.That(Selected()).IsEqualTo("orders-api/Demo");

        // As cards: down and up in the column, the nearest card where the app has none, and back into the column.
        page.Targets.ShowsCards = true;
        var walked = new List<string>();
        foreach (var step in new[] { 1, 1, 1, 1, -1 })
        {
            page.MoveLine(step);
            walked.Add(Selected());
        }

        await Assert.That(walked).IsEquivalentTo(["orders-api docs/Test", "web/Demo", "search-indexer/Prod", "search-indexer/Prod", "web/Demo"], CollectionOrdering.Matching);

        // Aside within the app, and no further at its ends; J walks on to the next app.
        await Assert.That(page.FoldSelection(1)).IsTrue();
        await Assert.That(Selected()).IsEqualTo("web/Demo");
        page.FoldSelection(-1);
        await Assert.That(Selected()).IsEqualTo("web/Prod");
        page.FoldSelection(-1);
        page.FoldSelection(-1);
        await Assert.That(Selected()).IsEqualTo("web/Test");
        page.MoveSelection(-1);
        await Assert.That(Selected()).IsEqualTo("orders-api docs/Test");

        // Up from the first app, whatever the column: the approvals, where the arrows aside open the others as before.
        page.StartAction("select-target:orders-api/Demo");
        page.MoveLine(-1);
        await Assert.That(page.ShowsApproval).IsTrue();
        var open = page.Approvals!.IsOthersOpen;
        await Assert.That(page.FoldSelection(open ? -1 : 1)).IsTrue();
        await Assert.That(page.Approvals.IsOthersOpen).IsEqualTo(!open);
    }

    [Test]
    public async Task The_first_choice_stays_through_the_other_form_a_refresh_and_a_new_approval()
    {
        // The targets are listed in another order than the environments, so the first card is not the first row.
        using var fixtures = new DefaultFixtures(withApprovals: false, profile: p => p with { Deployments = p.Deployments! with { Targets = [.. p.Targets.Reverse()] } });
        using var test = fixtures.Services();
        using var page = new DeploymentsViewModel(fixtures.Connection, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("search-indexer/Prod");

        page.Targets.ShowsCards = true;
        await Assert.That(page.Targets.VisibleRows()[0].Key).IsEqualTo("search-indexer/Test");
        fixtures.Capture.EmptyList = null;
        page.Refresh();
        await test.Sync.WhenSettledAsync();

        await Assert.That(page.Approvals!.HasRows).IsTrue();
        await Assert.That(page.Targets.Detail.Selected?.Key).IsEqualTo("search-indexer/Prod");

        // Until it is gone.
        page.StartAction("filter:nothing-is-called-this");
        await Assert.That(page.ShowsApproval).IsTrue();
    }

    [Test]
    public async Task The_filter_finds_what_a_card_shows()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new DeploymentsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();

        page.StartAction("filter:main, 10 Dec");
        await Assert.That(page.Targets.VisibleRows().Select(r => r.Key)).IsEquivalentTo(["web/Demo"]);
        page.StartAction("filter:waits for you");
        await Assert.That(page.Targets.VisibleRows().Select(r => r.Key)).IsEquivalentTo(["orders-api/Test", "web/Prod"]);

        // The words change with the approvals, and the filter follows.
        page.Targets.WaitsFor = _ => ApprovalWaitsFor.Others;
        page.Targets.ShowCards();
        await Assert.That(page.Targets.VisibleRows()).IsEmpty();
    }

    [Test]
    public async Task Any_other_move_forgets_the_column_the_arrows_aim_at()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        test.Services.Connection.LoadSaved();
        using var page = new DeploymentsViewModel(test.Services.Connection.Primary!, test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        page.Targets.ShowsCards = true;
        var others = new (string Name, Action Move, string Then)[]
        {
            ("none", () => { }, "web/Demo"),
            ("a click", () => page.Targets.Detail.Selection.SelectRow(page.Selected!), "web/Test"),
            ("Left at the edge", () => page.FoldSelection(-1), "web/Test"),
            ("J and K", () => { page.MoveSelection(1); page.MoveSelection(-1); }, "web/Test"),
        };
        foreach (var (name, move, then) in others)
        {
            page.StartAction("select-target:orders-api/Demo");
            page.MoveLine(1);
            await Assert.That(page.Targets.Detail.Selected!.Key).IsEqualTo("orders-api docs/Test");
            move();
            page.MoveLine(1);
            await Assert.That($"{name}: {page.Targets.Detail.Selected!.Key}").IsEqualTo($"{name}: {then}");
        }
    }
}
