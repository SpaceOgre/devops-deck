using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// The team's rule for "which environment is this work item on" (<see cref="WorkItemEnvironmentsRule"/> and
/// <see cref="LoadWorkItemEnvironments.CheckAsync"/>), one test per point of the rule, on invented data and a fake
/// ancestry answer.
/// </summary>
public class WorkItemEnvironmentsTeamRuleTests
{
    private static readonly Guid _project = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
    private static readonly Guid _repository = Guid.Parse("5a3c1e00-0000-4000-8000-000000000501");
    private static readonly VersioningSettings _versioning = new("orders-api", "v{major}.{minor}.{patch}", "main", "release/{major}.{minor}", true);
    private static readonly DateTimeOffset _dec8 = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

    private const string Test = "5c9d3f44a7b8c9d0e1f2a3b4c5d6e7f8a9b01194";
    private const string Prod = "3a7b1d22e5f6a7b8c9d0e1f2a3b4c5d6e7f81092";
    private const string Older = "1e5f9b00c3d4e5f6a7b8c9d0e1f2a3b4c5d60710";
    private const string Waiting = "7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6b";

    // 1. A change is a pull request: commit links are listed, never counted, and a listed pull request's merge commit is never counted twice.
    [Test]
    public async Task Point_1_commit_links_and_abandoned_pull_requests_are_listed_never_counted()
    {
        var pr = Merged(4831, "main", Commit(31), _dec8);
        IReadOnlyList<WorkItemChange> changes = [pr, CommitLink(Commit(31)), CommitLink(Commit(99)), PullRequest(4786, ChangeStatus.Abandoned, "main")];
        var asked = new List<AncestryPair>();

        var run = Run("Test", Test);
        var answer = await CheckAsync(changes, [run], pair =>
        {
            asked.Add(pair);
            return true;
        });

        await Assert.That(answer.Changes.Select(c => c.Change.Label)).IsEquivalentTo(["!4831"]);
        await Assert.That(asked.All(p => p.Commit == Commit(31))).IsTrue();
        await Assert.That(Describe(answer.Summaries[0])).IsEqualTo(Describe(new EnvironmentSummary(EnvironmentPresence.On, 1, 1, "main", [], run.Current, true)));
        await Assert.That(answer.Summaries[0]!.Since!.RunId).IsEqualTo(9119);
        // The abandoned one is left out of the line as of the table: the Pull requests section shows it, greyed.
        await Assert.That(answer.AlsoLinked).IsEqualTo($"Also linked, not counted: commit {Commit(31)[..8]} (!4831's merge commit), commit {Commit(99)[..8]}.");
        await Assert.That(WorkItemEnvironmentsRule.MergeCommitOf(changes[1], changes)).IsSameReferenceAs(pr);
        await Assert.That(WorkItemEnvironmentsRule.MergeCommitOf(changes[2], changes)).IsNull();
    }

    // 2. Only pull requests into main or a release branch count; release branch names are compared without case.
    [Test]
    public async Task Point_2_only_main_and_release_branches_count_and_release_branches_ignore_case()
    {
        await Assert.That(WorkItemEnvironmentsRule.BranchOf("main", _versioning).Kind).IsEqualTo(ChangeBranchKind.Main);
        await Assert.That(WorkItemEnvironmentsRule.BranchOf("Release/2.7", _versioning)).IsEqualTo(new ChangeBranch(ChangeBranchKind.Release, "Release/2.7", new VersionLine(2, 7)));
        await Assert.That(WorkItemEnvironmentsRule.BranchOf("feature/archive-search", _versioning).Kind).IsEqualTo(ChangeBranchKind.Other);
        await Assert.That(WorkItemEnvironmentsRule.BranchOf("release/next", _versioning).Kind).IsEqualTo(ChangeBranchKind.Other);
        await Assert.That(WorkItemEnvironmentsRule.BranchOf((string?)null, _versioning)).IsEqualTo(ChangeBranch.None);

        // A merged pull request into a feature branch never counts and never makes the item partly.
        var answer = await CheckAsync(
            [Merged(4801, "release/2.7", Commit(1), _dec8), Merged(4851, "feature/archive-search", Commit(51), _dec8)],
            [Run("Test", Test)],
            pair => pair.Commit == Commit(1));

        await Assert.That(answer.Changes[1].IsCounted).IsFalse();
        await Assert.That(answer.Changes[1].Cells).IsEmpty();
        await Assert.That(answer.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.On);
        await Assert.That(EnvironmentChangeRow.StateText(answer.Changes[1], "main")).IsEqualTo("not in main yet · merged into feature/archive-search");
    }

    // 3. The roll-up is per target branch: one branch all there, with no open pull request, is enough.
    [Test]
    public async Task Point_3_one_branch_all_there_is_on_even_while_another_branch_is_not()
    {
        var answer = await CheckAsync(
            [Merged(4801, "release/2.7", Commit(1), _dec8), Merged(4802, "main", Commit(2), _dec8.AddDays(6))],
            [Run("Prod", Test)],
            pair => pair.Commit == Commit(1));

        await Assert.That(answer.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.On);
        await Assert.That(answer.Summaries[0]!.Branch).IsEqualTo("release/2.7");
        await Assert.That(answer.Overall).StartsWith("On Prod");

        // Two pull requests into the same branch, with different case: one branch, and both must be there.
        var both = await CheckAsync(
            [Merged(4801, "release/2.7", Commit(1), _dec8), Merged(4803, "Release/2.7", Commit(3), _dec8)],
            [Run("Prod", Test)],
            pair => pair.Commit == Commit(1));
        await Assert.That(Describe(both.Summaries[0])).IsEqualTo(Describe(new EnvironmentSummary(EnvironmentPresence.Partly, 1, 2, "release/2.7", [])));
    }

    // 4. An open pull request into a branch keeps that branch from counting.
    [Test]
    public async Task Point_4_an_open_pull_request_keeps_its_branch_from_counting()
    {
        var answer = await CheckAsync(
            [Merged(4841, "release/2.7", Commit(41), _dec8), PullRequest(4842, ChangeStatus.Open, "release/2.7")],
            [Run("Test", Test)],
            _ => true);

        await Assert.That(Describe(answer.Summaries[0])).IsEqualTo(Describe(new EnvironmentSummary(EnvironmentPresence.Pending, 1, 1, "release/2.7", ["!4842"])));
        await Assert.That(answer.Overall).IsEqualTo("What is merged into release/2.7 is on Test, but !4842 into it is still open, so it is not all there yet.");

        // An open pull request into another branch keeps nothing from counting.
        var other = await CheckAsync(
            [Merged(4841, "release/2.7", Commit(41), _dec8), PullRequest(4843, ChangeStatus.Open, "feature/x")],
            [Run("Test", Test)],
            _ => true);
        await Assert.That(other.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.On);
    }

    // 5. Partly: no branch qualifies but some merged changes are there, counted within the closest branch.
    [Test]
    public async Task Point_5_partly_counts_within_the_closest_branch()
    {
        var release = new ChangeBranch(ChangeBranchKind.Release, "release/2.7", new VersionLine(2, 7));
        var main = new ChangeBranch(ChangeBranchKind.Main, "main", null);
        var @in = EnvironmentCellState.In;
        var notIn = EnvironmentCellState.NotIn;

        // 2 of 3 into main beats 1 of 2 into release/2.7 (the higher share).
        var summary = WorkItemEnvironmentsRule.Summary([new BranchCells(release, [@in, notIn], []), new BranchCells(main, [@in, @in, notIn], [])]);
        await Assert.That(Describe(summary)).IsEqualTo(Describe(new EnvironmentSummary(EnvironmentPresence.Partly, 2, 3, "main", [])));

        // The same share: the most there, then the branch without an open pull request, then the section's order.
        await Assert.That(WorkItemEnvironmentsRule.Closest([new BranchCells(release, [@in, notIn], []), new BranchCells(main, [@in, @in, notIn, notIn], [])]).Branch).IsEqualTo(main);
        await Assert.That(WorkItemEnvironmentsRule.Closest([new BranchCells(release, [@in, notIn], ["!1"]), new BranchCells(main, [@in, notIn], [])]).Branch).IsEqualTo(main);
        await Assert.That(WorkItemEnvironmentsRule.Closest([new BranchCells(release, [@in, notIn], []), new BranchCells(main, [@in, notIn], [])]).Branch).IsEqualTo(release);

        // Nothing there anywhere: off, never partly.
        await Assert.That(WorkItemEnvironmentsRule.Summary([new BranchCells(release, [notIn], []), new BranchCells(main, [notIn], [])])!.State).IsEqualTo(EnvironmentPresence.Off);
    }

    // 6. A pull request into main beside a release branch fix is a port: labelled, not an undeployed half.
    [Test]
    public async Task Point_6_a_pull_request_into_main_beside_a_release_branch_fix_is_a_port()
    {
        var fix = Merged(4801, "release/2.7", Commit(1), _dec8);
        var port = Merged(4802, "main", Commit(2), new DateTimeOffset(2026, 12, 14, 9, 10, 0, TimeSpan.Zero));
        await Assert.That(WorkItemEnvironmentsRule.IsPort(port, [fix, port], _versioning)).IsTrue();
        await Assert.That(WorkItemEnvironmentsRule.IsPort(port, [port], _versioning)).IsFalse();
        await Assert.That(WorkItemEnvironmentsRule.IsPort(fix, [fix, port], _versioning)).IsFalse();

        var answer = await CheckAsync([fix, port], [Run("Prod", Test)], pair => pair.Commit == Commit(1), tags: [Tag("v2.8.0", 8, 0, 14, 8)], sprints: [Sprint24()]);
        var row = answer.Changes[1];

        await Assert.That(row.IsPort).IsTrue();
        await Assert.That(EnvironmentChangeRow.StateText(row, "main")).IsEqualTo("port to main");
        await Assert.That(EnvironmentChangeRow.VersionText(row)).IsEqualTo("goes out with v2.9.0");
        await Assert.That(answer.Overall).DoesNotContain("Partly");
    }

    // 7. The first version: tags of the right kind only, from a minute before the merge, oldest by date, at most four.
    [Test]
    public async Task Point_7_version_candidates_are_tags_of_the_right_kind_from_a_minute_before_the_merge_oldest_by_date()
    {
        IReadOnlyList<VersionTag> tags =
        [
            Tag("v2.6.3", 6, 3, 9), Tag("v2.6.4", 6, 4, 10), Tag("v2.7.1", 7, 1, 9), Tag("v2.7.2", 7, 2, 15),
            Tag("v2.8.0", 8, 0, 14), Tag("v2.9.0", 9, 0, 28), Tag("v2.10.0", 10, 0, 18), Tag("v2.11.0", 11, 0, 20),
            Tag("v2.12.0", 12, 0, 22), Tag("v2.7.0", 7, 0, 1),
        ];

        // Into main: minor releases only (the older line's patches do not crowd them out), by date, at most four.
        var main = Merged(4861, "main", Commit(61), _dec8);
        await Assert.That(WorkItemEnvironmentsRule.VersionCandidates(main, tags, _versioning).Select(t => t.Name))
            .IsEquivalentTo(["v2.8.0", "v2.10.0", "v2.11.0", "v2.12.0"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // Into release/2.7: that line's tags only.
        var release = Merged(4801, "release/2.7", Commit(1), _dec8);
        await Assert.That(WorkItemEnvironmentsRule.VersionCandidates(release, tags, _versioning).Select(t => t.Name))
            .IsEquivalentTo(["v2.7.1", "v2.7.2"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // A tag dated 30 seconds before the merge still counts; 2 minutes before does not.
        IReadOnlyList<VersionTag> close = [Tag("v2.7.1", 7, 1, 8, 10, -30), Tag("v2.7.2", 7, 2, 8, 10, -120)];
        await Assert.That(WorkItemEnvironmentsRule.VersionCandidates(release, close, _versioning).Select(t => t.Name)).IsEquivalentTo(["v2.7.1"]);

        await Assert.That(WorkItemEnvironmentsRule.VersionCandidates(release with { ClosedAt = null }, tags, _versioning)).IsEmpty();
        await Assert.That(WorkItemEnvironmentsRule.VersionCandidates(Merged(4851, "feature/x", Commit(51), _dec8), tags, _versioning)).IsEmpty();
    }

    // 8. Not tagged yet: when it is expected, from the Releases slice's rules.
    [Test]
    public async Task Point_8_a_change_not_tagged_yet_says_when_it_is_expected()
    {
        IReadOnlyList<VersionTag> tags = [Tag("v2.7.0", 7, 0, 1), Tag("v2.7.1", 7, 1, 9), Tag("v2.8.0", 8, 0, 14, 8)];
        var onMain = Merged(4831, "main", Commit(31), new DateTimeOffset(2026, 12, 14, 8, 40, 0, TimeSpan.Zero));

        var expected = WorkItemEnvironmentsRule.Expected(onMain, tags, [Sprint24()], _versioning);
        await Assert.That(expected!.Text).IsEqualTo("v2.9.0, expected at the code freeze Mon 28 Dec");

        // Without sprint versions: one minor above the highest x.y.0.
        await Assert.That(WorkItemEnvironmentsRule.Expected(onMain, tags, [], _versioning)!.Text).IsEqualTo("expected in v2.9.0");

        // On a release branch: the line's next patch.
        var onRelease = Merged(4801, "release/2.7", Commit(1), new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(WorkItemEnvironmentsRule.Expected(onRelease, tags, [Sprint24()], _versioning)!.Text).IsEqualTo("expected with the next patch v2.7.2");

        // A tag of its kind dated after the merge, or one with no date that could be newer: it may be tagged, so nothing is said.
        await Assert.That(WorkItemEnvironmentsRule.Expected(onMain with { ClosedAt = _dec8 }, tags, [Sprint24()], _versioning)).IsNull();
        IReadOnlyList<VersionTag> undated = [.. tags, Tag("v2.9.0", 9, 0, 14) with { Date = null }];
        await Assert.That(WorkItemEnvironmentsRule.Expected(onMain, undated, [Sprint24()], _versioning)).IsNull();
        await Assert.That(WorkItemEnvironmentsRule.Expected(onMain, [], [Sprint24()], _versioning)).IsNull();

        // In the row: "not tagged yet · …".
        var answer = await CheckAsync([onMain], [Run("Test", Test)], _ => false, tags: tags, sprints: [Sprint24()]);
        await Assert.That(EnvironmentChangeRow.VersionText(answer.Changes[0])).IsEqualTo("not tagged yet · v2.9.0, expected at the code freeze Mon 28 Dec");
        await Assert.That(answer.Overall).EndsWith("!4831 is not tagged yet: v2.9.0, expected at the code freeze Mon 28 Dec.");
    }

    // The merge day is its calendar day in the user's time zone, and the freeze day itself is frozen.
    [Test]
    public async Task The_merge_day_is_local_and_a_merge_on_the_freeze_day_goes_out_with_the_sprint_after()
    {
        IReadOnlyList<VersionTag> tags = [Tag("v2.7.0", 7, 0, 1), Tag("v2.8.0", 8, 0, 14, 8)];
        IReadOnlyList<SprintVersion> sprints = [Sprint24(), Sprint25()];
        var plusOne = TimeZoneInfo.CreateCustomTimeZone("Test+1", TimeSpan.FromHours(1), "Test+1", "Test+1");
        string? Text(DateTimeOffset merged, TimeZoneInfo zone) =>
            WorkItemEnvironmentsRule.Expected(Merged(4831, "main", Commit(31), merged), tags, sprints, _versioning, null, zone)?.Text;

        // 27 Dec 22:30 UTC is still the 27th at UTC+1's 23:30: before the freeze of Mon 28 Dec.
        await Assert.That(Text(new DateTimeOffset(2026, 12, 27, 22, 30, 0, TimeSpan.Zero), plusOne)).IsEqualTo("v2.9.0, expected at the code freeze Mon 28 Dec");

        // 27 Dec 23:30 UTC is 00:30 on the 28th at UTC+1: on the freeze day, so the sprint after (UTC alone said the 27th).
        await Assert.That(Text(new DateTimeOffset(2026, 12, 27, 23, 30, 0, TimeSpan.Zero), plusOne)).IsEqualTo("v2.10.0, expected at the code freeze Mon 11 Jan");
        await Assert.That(Text(new DateTimeOffset(2026, 12, 27, 23, 30, 0, TimeSpan.Zero), TimeZoneInfo.Utc)).IsEqualTo("v2.9.0, expected at the code freeze Mon 28 Dec");

        // During the freeze day itself: frozen, the sprint after.
        await Assert.That(Text(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc)).IsEqualTo("v2.10.0, expected at the code freeze Mon 11 Jan");
        await Assert.That(WorkItemEnvironmentsRule.MergeDay(new DateTimeOffset(2026, 12, 27, 23, 30, 0, TimeSpan.Zero), plusOne)).IsEqualTo(new DateOnly(2026, 12, 28));
    }

    // A later tag of its kind that was asked and does not hold it says nothing: the next minor version.
    [Test]
    public async Task A_later_tag_that_does_not_hold_it_leaves_the_next_minor_version_expected()
    {
        // Merged into main on 12 Dec, after release/2.8 was cut; v2.8.0 is tagged on 14 Dec on that branch without it.
        IReadOnlyList<VersionTag> tags = [Tag("v2.7.0", 7, 0, 1), Tag("v2.8.0", 8, 0, 14, 8)];
        var change = Merged(4831, "main", Commit(31), new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero));

        var answer = await CheckAsync([change], [Run("Test", Test)], _ => false, tags: tags, sprints: [Sprint24()]);

        await Assert.That(answer.Changes[0].FirstVersion).IsNull();
        await Assert.That(answer.Changes[0].Expected!.Text).IsEqualTo("v2.9.0, expected at the code freeze Mon 28 Dec");

        // Not known whether v2.8.0 holds it (its check failed): nothing is said.
        var unknown = await CheckAsync([change], [Run("Test", Test)], pair => pair.Holder == Test ? false : throw new AdoApiException(AdoErrorKind.Server, "HTTP 500"), tags: tags, sprints: [Sprint24()]);
        await Assert.That(unknown.Changes[0].Expected).IsNull();
    }

    // Pull requests read before the versioned repository was known count once it is known (the changes
    // are worked out from the Pull requests section's read on every answer, no request).
    [Test]
    public async Task Pull_requests_read_before_the_versioned_repository_was_known_are_classified_once_it_is()
    {
        var other = Guid.Parse("5a3c1e00-0000-4000-8000-000000000502");
        var own = new GitArtifact(GitArtifactKind.PullRequest, _project, _repository, null, 4801);
        var elsewhere = new GitArtifact(GitArtifactKind.PullRequest, _project, other, null, 4802);
        IReadOnlyList<LinkedPullRequest> read =
        [
            new(own, LinkedPullRequestState.Completed, Read(4801, "release/2.7", 1, "orders-api")),
            new(elsewhere, LinkedPullRequestState.Completed, Read(4802, "main", 2, "billing-web")),
        ];

        var before = LoadWorkItemEnvironments.Changes([own, elsewhere], read, _project, null);
        await Assert.That(before.Select(c => c.Status)).IsEquivalentTo([ChangeStatus.Merged, ChangeStatus.Merged], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var again = LoadWorkItemEnvironments.Changes([own, elsewhere], read, _project, _repository);
        await Assert.That(again[0].Status).IsEqualTo(ChangeStatus.Merged);
        await Assert.That((again[1].Status, again[1].Title, again[1].Repository)).IsEqualTo((ChangeStatus.OtherRepository, "Read 4802", "billing-web"));
        await Assert.That(WorkItemEnvironmentsRule.Counts(again[1], _versioning)).IsFalse();
    }

    private static GitPullRequest Read(int id, string target, int commit, string repository) =>
        new(id, $"Read {id}", null, PullRequestStatus.Completed, false, null, null, null, $"refs/heads/{target}", default,
            new GitRepositoryRef(Guid.Empty, repository, null, null), null, null, null, null)
        {
            LastMergeCommit = new GitCommitRef(Commit(commit), null, null, null, false),
            ClosedDate = _dec8,
        };

    // A redeploy took its commit when its source run was queued: that queue time rules a pair out.
    [Test]
    public async Task A_redeploy_is_ruled_out_by_its_source_runs_queue_time()
    {
        var change = Merged(4801, "release/2.7", Commit(1), _dec8);
        var redeploy = Deployment(9140, DeployStageState.Succeeded, "v2.7.0", queued: _dec8.AddDays(2)) with { RedeployOf = 9109 };

        await Assert.That(WorkItemEnvironmentsRule.CannotContain(change, new DeploymentAt(redeploy, Prod))).IsFalse();
        await Assert.That(WorkItemEnvironmentsRule.CannotContain(change, new DeploymentAt(redeploy, Prod, _dec8.AddDays(-8)))).IsTrue();

        var answer = await CheckAsync([change], [new EnvironmentRun("Prod", redeploy, Prod, CurrentBuiltFrom: _dec8.AddDays(-8))], _ => true);
        await Assert.That(answer.Requests).IsEqualTo(0);
        await Assert.That(answer.Changes[0].Cells[0].State).IsEqualTo(EnvironmentCellState.NotIn);
    }

    // A release branch's candidates include its line's x.y.0; with no tag of the line yet it goes out
    // with that x.y.0.
    [Test]
    public async Task A_release_branch_fix_before_its_first_tag_goes_out_with_the_lines_x_y_0()
    {
        var change = Merged(4891, "release/2.9", Commit(91), _dec8);
        IReadOnlyList<VersionTag> tags = [Tag("v2.8.0", 8, 0, 1), Tag("v2.9.0", 9, 0, 14)];
        await Assert.That(WorkItemEnvironmentsRule.VersionCandidates(change, tags, _versioning).Select(t => t.Name)).IsEquivalentTo(["v2.9.0"]);

        var expected = WorkItemEnvironmentsRule.Expected(change, [Tag("v2.8.0", 8, 0, 1)], [], _versioning);
        await Assert.That(expected!.Text).IsEqualTo("expected in v2.9.0");
        await Assert.That(expected.IsPatch).IsFalse();
    }

    // 9. Incoming: an in-flight deployment that holds the change shows in the cell instead of a dash.
    [Test]
    public async Task Point_9_a_deployment_on_its_way_that_holds_the_change_shows_in_the_cell()
    {
        var change = Merged(4861, "main", Commit(61), _dec8);
        var waiting = Deployment(9131, DeployStageState.Waiting, "v2.8.0", queued: _dec8.AddDays(6));
        var run = Run("Test", Test) with { Incoming = [new DeploymentAt(waiting, Waiting)] };

        var answer = await CheckAsync([change], [run], pair => pair.Holder == Waiting);

        var cell = answer.Changes[0].Cells[0];
        await Assert.That(cell.State).IsEqualTo(EnvironmentCellState.Coming);
        await Assert.That(cell.Incoming).IsSameReferenceAs(waiting);
        await Assert.That(answer.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.Off);
        await Assert.That(answer.Overall).IsEqualTo("Not on Test. On its way to Test: v2.8.0, waiting for approval, contains !4861.");
        await Assert.That(DeploymentPresenter.InFlightText(waiting with { State = DeployStageState.Running })).IsEqualTo("deploying");
        await Assert.That(DeploymentPresenter.InFlightText(waiting with { State = DeployStageState.Queued })).IsEqualTo("queued");

        // One that need not go there is not said to be on its way.
        var unsure = Run("Test", Test) with { Incoming = [new DeploymentAt(waiting with { State = DeployStageState.Queued, MayGoTo = "Test" }, Waiting)] };
        await Assert.That((await CheckAsync([change], [unsure], pair => pair.Holder == Waiting)).Overall)
            .IsEqualTo("Not on Test. v2.8.0 may go to Test and contains !4861.");

        // Nor does it hide one that is, whichever change comes first.
        var other = Merged(4870, "main", Commit(70), _dec8);
        var may = Deployment(9126, DeployStageState.Queued, "v2.8.1", queued: _dec8.AddDays(7)) with { MayGoTo = "Test" };
        var mixed = Run("Test", Test) with { Incoming = [new DeploymentAt(waiting, Waiting), new DeploymentAt(may, Older)] };
        var both = await CheckAsync([other, change], [mixed], pair => pair.Holder == Older || (pair.Holder == Waiting && pair.Commit == change.Commit));
        await Assert.That(both.Changes.Select(c => c.Cells[0].Incoming!.Label)).IsEquivalentTo(["v2.8.1", "v2.8.0"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(both.Overall).IsEqualTo("Not on Test. On its way to Test: v2.8.0, waiting for approval, contains !4861.");

        // An in-flight run queued before the merge cannot hold it: no request.
        var early = Run("Test", Test) with { Incoming = [new DeploymentAt(waiting with { QueuedAt = _dec8.AddDays(-1) }, Waiting)] };
        var none = await CheckAsync([change], [early], _ => true, current: Deployment(9119, DeployStageState.Succeeded, "v2.7.1", queued: _dec8.AddDays(-2)));
        await Assert.That(none.Changes[0].Cells[0].State).IsEqualTo(EnvironmentCellState.NotIn);
        await Assert.That(none.Requests).IsEqualTo(0);
    }

    // 10. Since when: the deployment that first brought it, "or earlier" when the oldest read already holds it.
    [Test]
    public async Task Point_10_on_names_the_deployment_that_first_brought_it()
    {
        var change = Merged(4801, "release/2.7", Commit(1), _dec8);
        var current = Deployment(9126, DeployStageState.Succeeded, "v2.7.2", queued: _dec8.AddDays(5));
        var first = Deployment(9119, DeployStageState.Succeeded, "v2.7.1", queued: _dec8.AddDays(1));
        var before = Deployment(9112, DeployStageState.Succeeded, "v2.7.0", queued: _dec8.AddDays(-3));
        var run = new EnvironmentRun("Prod", current, Test, [], [new DeploymentAt(first, Older), new DeploymentAt(before, Prod)]);

        var answer = await CheckAsync([change], [run], _ => true);

        // 9112 was queued before the merge: it cannot hold it, so 9119 first brought it, with no request for 9112.
        await Assert.That(answer.Summaries[0]!.Since).IsSameReferenceAs(first);
        await Assert.That(answer.Summaries[0]!.SinceOrEarlier).IsFalse();
        await Assert.That(answer.Overall).IsEqualTo("On Prod (since v2.7.1, run 20261209.1).");
        await Assert.That(answer.Requests).IsEqualTo(2);

        // The oldest deployment read holds it too: "or earlier".
        var oldest = await CheckAsync([change], [run with { Earlier = [new DeploymentAt(first, Older)] }], _ => true);
        await Assert.That(oldest.Overall).IsEqualTo("On Prod (since v2.7.1, run 20261209.1 or earlier).");
    }

    // 11. Story roll-up: none in the live check; a story shows its own links only.
    [Test]
    public async Task Point_11_a_story_shows_its_own_links_only()
    {
        // The check is given the item's own changes and nothing else: no child's pull requests are read or rolled up.
        var answer = await CheckAsync([Merged(4785, "release/2.7", Commit(85), _dec8)], [Run("Test", Test)], _ => true);
        await Assert.That(answer.Changes.Count).IsEqualTo(1);
        await Assert.That(answer.Summaries[0]!.Of).IsEqualTo(1);
    }

    // 12. The disagreement line does not fire for a hotfix with its port, an open follow-up or a feature branch.
    [Test]
    public async Task Point_12_the_fields_do_not_disagree_in_the_hotfix_open_follow_up_and_feature_branch_cases()
    {
        var item = Item(("Test", "Custom.OnTest", "v2.7.1"), ("Prod", "Custom.OnProd", "v2.7.1"));
        IReadOnlyList<EnvironmentField> fields = [new("Test", "Custom.OnTest", null), new("Prod", "Custom.OnProd", null)];
        IReadOnlyList<EnvironmentRun> runs = [Run("Test", Test), Run("Prod", Test)];

        var hotfix = await CheckAsync([Merged(4801, "release/2.7", Commit(1), _dec8), Merged(4802, "main", Commit(2), _dec8)], runs, p => p.Commit == Commit(1), item: item, fields: fields);
        var followUp = await CheckAsync([Merged(4841, "release/2.7", Commit(41), _dec8), PullRequest(4842, ChangeStatus.Open, "release/2.7")], runs, _ => true, item: item, fields: fields);
        var feature = await CheckAsync([Merged(4851, "feature/x", Commit(51), _dec8)], runs, _ => true, item: Item(), fields: fields);

        await Assert.That(hotfix.Disagreements).IsEmpty();
        await Assert.That(followUp.Disagreements).IsEmpty();
        await Assert.That(feature.Disagreements).IsEmpty();

        // Still fires where the field says it is there and nothing of it is.
        var missing = await CheckAsync([Merged(4801, "release/2.7", Commit(1), _dec8)], runs, _ => false, item: item, fields: fields);
        await Assert.That(missing.Disagreements.Count).IsEqualTo(2);
    }

    // A completed pull request that cannot be checked (no merge commit) or a pull request that could not
    // be read is part of "every merged pull request": the branch cannot be on, it is not known, and the reason is said.
    [Test]
    public async Task A_completed_pull_request_without_a_merge_commit_makes_its_branch_not_known_never_on()
    {
        var on = Merged(4801, "release/2.7", Commit(1), _dec8);
        var noMerge = PullRequest(4802, ChangeStatus.NoMergeCommit, "release/2.7");

        var answer = await CheckAsync([on, noMerge], [Run("Prod", Prod)], _ => true);

        await Assert.That(answer.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.Unknown);
        await Assert.That(answer.Summaries[0]!.Of).IsEqualTo(1);
        await Assert.That(answer.Overall).IsEqualTo("Not known for Prod: !4802 is completed, but Azure DevOps sent no merge commit to check.");

        // Only that pull request into the branch: not known either, never "no pull request is merged".
        var alone = await CheckAsync([noMerge], [Run("Prod", Prod)], _ => true);
        await Assert.That(alone.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.Unknown);

        // Into a branch that does not count: it changes nothing.
        var feature = await CheckAsync([on, PullRequest(4803, ChangeStatus.NoMergeCommit, "feature/x")], [Run("Prod", Prod)], _ => true);
        await Assert.That(feature.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.On);
    }

    [Test]
    public async Task A_pull_request_that_could_not_be_read_makes_every_branch_not_known()
    {
        var on = Merged(4801, "release/2.7", Commit(1), _dec8);
        var failed = new WorkItemChange(new GitArtifact(GitArtifactKind.PullRequest, _project, _repository, null, 4804), ChangeStatus.ReadFailed, Error: "Azure DevOps answered with HTTP 500.");

        // It may be an open pull request into release/2.7: the item cannot be said to be on.
        var answer = await CheckAsync([on, failed], [Run("Prod", Prod)], _ => true);
        await Assert.That(answer.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.Unknown);
        await Assert.That(answer.Overall).IsEqualTo("Not known for Prod: !4804 could not be read.");

        // Alone: not known, not "no pull request of it is merged".
        var alone = await CheckAsync([failed], [Run("Prod", Prod)], _ => true);
        await Assert.That(alone.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.Unknown);
        await Assert.That(alone.Overall).IsEqualTo("Not known for Prod: !4804 could not be read.");

        // Where a branch is not all there anyway, it stays partly or off.
        var off = await CheckAsync([on, failed], [Run("Prod", Prod)], _ => false);
        await Assert.That(off.Summaries[0]!.State).IsEqualTo(EnvironmentPresence.Off);
    }

    // Every cell is checked before anything on its way, so in-flight checks never starve a cell.
    [Test]
    public async Task Every_cell_is_checked_before_what_is_on_its_way()
    {
        IReadOnlyList<WorkItemChange> changes = [.. Enumerable.Range(1, 3).Select(i => Merged(4800 + i, "main", Commit(i), _dec8))];
        var incoming = Enumerable.Range(0, 20)
            .Select(i => new DeploymentAt(Deployment(9200 + i, DeployStageState.Queued, "v2.8.0", queued: _dec8.AddDays(6)), (0x100 + i).ToString("x40", System.Globalization.CultureInfo.InvariantCulture)))
            .ToList();
        IReadOnlyList<EnvironmentRun> runs = [Run("Test", Test) with { Incoming = incoming }, Run("Prod", Prod) with { Incoming = incoming }];

        var answer = await CheckAsync(changes, runs, _ => false);

        // 6 cells first, then 24 of the 120 in-flight checks: the cap is reached, and no cell is left unknown.
        await Assert.That(answer.Changes.SelectMany(c => c.Cells).Select(c => c.State).Distinct()).IsEquivalentTo([EnvironmentCellState.NotIn]);
        await Assert.That(answer.CapReached).IsTrue();
        await Assert.That(answer.Requests).IsEqualTo(CommitAncestry.MaxChecksPerSelection);
    }

    // The pending sentence names each environment's own branch and open pull requests.
    [Test]
    public async Task Pending_on_two_branches_says_each_branch_with_its_own_open_pull_request()
    {
        IReadOnlyList<WorkItemChange> changes =
        [
            Merged(4801, "release/2.7", Commit(1), _dec8),
            PullRequest(4802, ChangeStatus.Open, "release/2.7"),
            Merged(4803, "main", Commit(3), _dec8),
            PullRequest(4804, ChangeStatus.Open, "main"),
        ];

        var answer = await CheckAsync(changes, [Run("Test", Test), Run("Prod", Prod)], pair =>
            pair.Holder == Test ? pair.Commit == Commit(1) : pair.Commit == Commit(3));

        await Assert.That(answer.Summaries.Select(s => $"{s!.State} {s.Branch}")).IsEquivalentTo(["Pending release/2.7", "Pending main"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(answer.Overall).IsEqualTo(
            "What is merged into release/2.7 is on Test, but !4802 into it is still open, so it is not all there yet. "
            + "What is merged into main is on Prod, but !4804 into it is still open, so it is not all there yet.");
    }

    [Test]
    public async Task The_cap_counts_cells_incoming_versions_and_since_together()
    {
        var change = Merged(4801, "release/2.7", Commit(1), _dec8);
        var waiting = Deployment(9131, DeployStageState.Waiting, "v2.8.0", queued: _dec8.AddDays(6));
        var runs = Enumerable.Range(0, 40).Select(i => Run($"E{i}", i.ToString("x40", System.Globalization.CultureInfo.InvariantCulture)) with
        {
            Incoming = [new DeploymentAt(waiting, Waiting)],
        }).ToList();

        var answer = await CheckAsync([change], runs, _ => false);

        await Assert.That(answer.Requests).IsEqualTo(CommitAncestry.MaxChecksPerSelection);
        await Assert.That(answer.CapReached).IsTrue();
    }

    private static Task<WorkItemEnvironments> CheckAsync(
        IReadOnlyList<WorkItemChange> changes,
        IReadOnlyList<EnvironmentRun> runs,
        Func<AncestryPair, bool> contains,
        IReadOnlyList<VersionTag>? tags = null,
        IReadOnlyList<SprintVersion>? sprints = null,
        Deployment? current = null,
        WorkItemSnapshot? item = null,
        IReadOnlyList<EnvironmentField>? fields = null) =>
        LoadWorkItemEnvironments.CheckAsync(
            item ?? Item(),
            changes,
            0,
            current is null ? runs : [.. runs.Select(r => r with { Current = current })],
            new ReleaseOutlook(_versioning, tags ?? [], sprints ?? [], TimeZoneInfo.Utc),
            fields ?? [],
            (pair, _) => Task.FromResult(contains(pair)),
            _ => false,
            CancellationToken.None);

    private static string Commit(int n) => n.ToString("x8", System.Globalization.CultureInfo.InvariantCulture) + new string('c', 32);

    private static WorkItemChange Merged(int id, string target, string merge, DateTimeOffset closed) =>
        new(new GitArtifact(GitArtifactKind.PullRequest, _project, _repository, null, id), ChangeStatus.Merged, merge, $"Change {id}", target, closed, "orders-api");

    private static WorkItemChange PullRequest(int id, ChangeStatus status, string target) =>
        new(new GitArtifact(GitArtifactKind.PullRequest, _project, _repository, null, id), status, null, $"Change {id}", target, null, "orders-api");

    private static WorkItemChange CommitLink(string commit) =>
        new(new GitArtifact(GitArtifactKind.Commit, _project, _repository, commit, null), ChangeStatus.Committed, commit);

    private static EnvironmentRun Run(string environment, string commit) =>
        new(environment, Deployment(9119, DeployStageState.Succeeded, "v2.7.1", queued: _dec8.AddDays(1)), commit);

    private static Deployment Deployment(int run, DeployStageState state, string label, DateTimeOffset queued) =>
        new(run, run switch { 9131 => "20261214.3", 9126 => "20261213.1", 9112 => "20261125.1", _ => "20261209.1" }, 51, "orders-api Deploy", state,
            queued.AddMinutes(30), queued, label, VersionNames.TryParseTag(_versioning.Tag, label), null, 1, null, "Alex Example", null, null, "Deploy", null);

    private static VersionTag Tag(string name, int minor, int patch, int day, int hour = 0, int seconds = 0)
    {
        var date = new DateTimeOffset(2026, 12, day, hour, 0, 0, TimeSpan.Zero).AddSeconds(seconds);
        return new VersionTag(name, new VersionNumber(2, minor, patch), new string('a', 40), string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{minor:x2}{patch:x2}").PadRight(40, 'd'), false, date);
    }

    private static SprintVersion Sprint24()
    {
        var sprint = new Sprint(Guid.Parse("5a3c1e00-0000-4000-8000-000000002400"), "Sprint 24", @"Sample Project\Sprint 24", new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var dates = new SprintDates(sprint, new DateOnly(2026, 12, 14), new DateOnly(2027, 1, 1), new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 4));
        return new SprintVersion(dates, new VersionLine(2, 9), null, IsExpected: true);
    }

    private static SprintVersion Sprint25()
    {
        var sprint = new Sprint(Guid.Parse("5a3c1e00-0000-4000-8000-000000002500"), "Sprint 25", @"Sample Project\Sprint 25", new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 15, 0, 0, 0, TimeSpan.Zero));
        var dates = new SprintDates(sprint, new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 15), new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 18));
        return new SprintVersion(dates, new VersionLine(2, 10), null, IsExpected: true);
    }

    private static WorkItemSnapshot Item(params (string Environment, string Field, string Value)[] deployed) =>
        new(4132, 1, "Task", "Render the invoice template to PDF", "Closed", null, null, null, null, null, string.Empty, false,
            Deployed: deployed.Length == 0 ? null : [.. deployed.Select(d => new DeployedField(d.Environment, d.Field, d.Value, null))]);

    private static string Describe(EnvironmentSummary? summary) => summary is null ? "none"
        : $"{summary.State} {summary.In}/{summary.Of} {summary.Branch} [{string.Join(",", summary.Open ?? [])}] {summary.Since?.RunId} {summary.SinceOrEarlier}";
}
