using System.Text.Json;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Features.WorkItems;

/// <summary>
/// Which environment a work item is on: the fields its row badges read, and the live rule the pane runs
/// for the selected item, each on invented data.
/// </summary>
public class WorkItemEnvironmentRulesTests
{
    private static readonly Guid _project = Guid.Parse("5a3c1e00-0000-4000-8000-000000000101");
    private static readonly Guid _repository = Guid.Parse("5a3c1e00-0000-4000-8000-000000000501");
    private const string Merge = "e47901a2b3c4d5e6f708192a3b4c5d6e7f809102";
    private const string Holder = "5c9d3f44a7b8c9d0e1f2a3b4c5d6e7f8a9b01194";
    private const string OtherHolder = "3a7b1d22e5f6a7b8c9d0e1f2a3b4c5d6e7f81092";

    private static readonly ConnectionProfile _profile = new(
        Environments:
        [
            new EnvironmentSettings("Test", "#E07B39", "Custom.OnTest"),
            new EnvironmentSettings("Prod", "#3FA34D", "Custom.OnProd", Production: true),
            new EnvironmentSettings("Staging", "#336699", "Custom.OnStaging"),
            new EnvironmentSettings("Lab"),
        ]);

    private static readonly IReadOnlyList<EnvironmentField> _fields = WorkItemEnvironmentFields.Of(_profile);

    private static readonly VersioningSettings _versioning = new("orders-api", "v{major}.{minor}.{patch}", "main", "release/{major}.{minor}", true);

    [Test]
    public async Task The_fields_are_the_environments_that_name_one_in_promotion_order()
    {
        await Assert.That(_fields.Select(f => f.Field)).IsEquivalentTo(
            ["Custom.OnTest", "Custom.OnProd", "Custom.OnStaging"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(WorkItemEnvironmentFields.BatchFields(_profile).Skip(LoadWorkItems.Fields.Count))
            .IsEquivalentTo(["Custom.OnTest", "Custom.OnProd", "Custom.OnStaging"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Without_fields_a_batch_asks_for_what_it_asked_before()
    {
        await Assert.That(WorkItemEnvironmentFields.BatchFields(new ConnectionProfile())).IsSameReferenceAs(LoadWorkItems.Fields);
        await Assert.That(WorkItemEnvironmentFields.BatchFields(null)).IsSameReferenceAs(LoadWorkItems.Fields);
        var item = WorkItem(("Custom.OnTest", "v2.7.1"));
        await Assert.That(LoadWorkItems.Map(item, Guid.Empty).Deployed).IsNull();
    }

    [Test]
    public async Task A_field_with_text_is_reached_an_empty_or_missing_one_is_not()
    {
        var item = WorkItem(("Custom.OnProd", "v2.7.1"), ("Custom.OnTest", "  "), ("Custom.OnStaging", 20261209));
        var read = WorkItemEnvironmentFields.Read(item, _fields)!;

        // In promotion order (Test is blank), a number read as its text.
        await Assert.That(read.Select(d => $"{d.Environment}={d.Value}")).IsEquivalentTo(
            ["Prod=v2.7.1", "Staging=20261209"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(WorkItemEnvironmentFields.Read(WorkItem(), _fields)).IsNull();
    }

    [Test]
    public async Task Badges_take_the_profiles_colour_and_a_dot_when_no_badge_has_it()
    {
        var item = Snapshot(Deployed(("Test", "v2.7.1"), ("Prod", "v2.7.1"), ("Staging", "a-very-long-run-name-20261209.3")));
        var badges = WorkItemEnvironmentFields.Badges(item);

        await Assert.That(badges.Badges.Select(b => b.Tone)).IsEquivalentTo(
            [BadgeTone.Orange, BadgeTone.Green, BadgeTone.Neutral], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(badges.Badges.Select(b => b.HasColour)).IsEquivalentTo([false, false, true], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(badges.Badges[0].Text).IsEqualTo("Test v2.7.1");
        await Assert.That(badges.Badges[2].Text).IsEqualTo("Staging a-very-long-run…");
        await Assert.That(badges.Badges[2].ToolTip).IsEqualTo("On Staging since a-very-long-run-name-20261209.3, as the deploy step wrote it in Custom.OnStaging.");

        // Compact: the last environment by name; the tooltip names them all.
        await Assert.That(badges.Compact!.Text).IsEqualTo("Staging");
        await Assert.That(badges.ToolTip.Split(Environment.NewLine).Length).IsEqualTo(3);
        await Assert.That(WorkItemEnvironmentFields.Badges(Snapshot(null)).Any).IsFalse();
    }

    [Test]
    public async Task Git_links_count_pull_requests_and_commits_once_and_the_other_git_links_as_unreadable()
    {
        var pr = ArtifactUris.PullRequest(_project, _repository, 4785);
        var links = WorkItemGitLinks.Of(
        [
            Relation("ArtifactLink", pr),
            Relation("ArtifactLink", pr),
            Relation("ArtifactLink", ArtifactUris.Commit(_project, _repository, Merge)),
            Relation("ArtifactLink", $"vstfs:///Git/Ref/{_project}%2F{_repository}%2FGBmain"),
            Relation("ArtifactLink", "vstfs:///Git/Commit/not-a-guid%2Fx%2Fy"),
            Relation("ArtifactLink", "vstfs:///Build/Build/9119"),
            Relation("System.LinkTypes.Hierarchy-Forward", "https://dev.azure.com/o/_apis/wit/workItems/1"),
        ]);

        await Assert.That(links.Artifacts.Count).IsEqualTo(2);
        await Assert.That(links.Unreadable).IsEqualTo(2);
        await Assert.That(WorkItemGitLinks.Of(null).Any).IsFalse();
    }

    [Test]
    [Arguments(PullRequestStatus.Completed, true, ChangeStatus.Merged)]
    [Arguments(PullRequestStatus.Completed, false, ChangeStatus.NoMergeCommit)]
    [Arguments(PullRequestStatus.Abandoned, true, ChangeStatus.Abandoned)]
    [Arguments(PullRequestStatus.Active, true, ChangeStatus.Open)]
    public async Task A_pull_request_counts_once_completed_with_a_merge_commit(PullRequestStatus status, bool withMerge, ChangeStatus expected)
    {
        var pullRequest = new GitPullRequest(4785, "t", null, status, false, null, null, null, "refs/heads/release/2.7", default, null, null, null, null, null)
        {
            LastMergeCommit = withMerge ? new GitCommitRef(Merge.ToUpperInvariant(), null, null, null, false) : null,
        };

        var change = LoadWorkItemEnvironments.Map(PullRequestArtifact(4785), pullRequest);

        await Assert.That(change.Status).IsEqualTo(expected);
        await Assert.That(change.TargetBranch).IsEqualTo("release/2.7");
        await Assert.That(change.Commit).IsEqualTo(expected == ChangeStatus.Merged ? Merge : null);
        await Assert.That(change.IsMerged).IsEqualTo(expected == ChangeStatus.Merged);
    }

    [Test]
    public async Task Each_state_of_a_change_says_why_in_words()
    {
        await Assert.That(State(Change(ChangeStatus.Abandoned))).IsEqualTo("abandoned: never merged, so it counts nowhere");
        await Assert.That(State(Change(ChangeStatus.OtherProject))).IsEqualTo("in another project: not read");
        await Assert.That(State(Change(ChangeStatus.OtherRepository)))
            .IsEqualTo("not in the versioned repository: what is deployed is not built from it");
        await Assert.That(State(Change(ChangeStatus.ReadFailed) with { Error = "Azure DevOps answered with HTTP 404." }))
            .IsEqualTo("could not be read: Azure DevOps answered with HTTP 404.");
        await Assert.That(State(Change(ChangeStatus.Merged) with { TargetBranch = "main" })).IsEqualTo("merged into main");
        await Assert.That(State(Change(ChangeStatus.Open))).IsEqualTo("open into release/2.7: not merged yet");

        // A commit linked as it is says nothing after "Commit de2ebb60": the word would only repeat the title.
        await Assert.That(State(Change(ChangeStatus.Committed))).IsEmpty();
    }

    [Test]
    public async Task Cells_are_in_not_in_nothing_deployed_or_unknown()
    {
        var run = new EnvironmentRun("Test", Deployment(9119), Holder);
        await Assert.That(WorkItemEnvironmentsRule.Cell(run, true)).IsEqualTo(EnvironmentCellState.In);
        await Assert.That(WorkItemEnvironmentsRule.Cell(run, false)).IsEqualTo(EnvironmentCellState.NotIn);
        await Assert.That(WorkItemEnvironmentsRule.Cell(run, null)).IsEqualTo(EnvironmentCellState.Unknown);
        await Assert.That(WorkItemEnvironmentsRule.Cell(new EnvironmentRun("Prod", null, null), null)).IsEqualTo(EnvironmentCellState.NothingDeployed);
    }

    [Test]
    public async Task A_cell_reads_as_not_known_where_nothing_is_known_to_run()
    {
        await Assert.That(new EnvironmentCell(EnvironmentCellState.NothingDeployed, string.Empty).Text).IsEqualTo("?");
        await Assert.That(new EnvironmentCell(EnvironmentCellState.Unknown, string.Empty).Text).IsEqualTo("?");
        await Assert.That(new EnvironmentCell(EnvironmentCellState.NotIn, string.Empty).Text).IsEqualTo("–");
    }

    [Test]
    public async Task The_item_on_an_environment_is_on_partly_off_or_unknown()
    {
        var @in = EnvironmentCellState.In;
        var notIn = EnvironmentCellState.NotIn;
        var unknown = EnvironmentCellState.Unknown;
        static EnvironmentSummary? One(params EnvironmentCellState[] cells) =>
            WorkItemEnvironmentsRule.Summary([new BranchCells(new ChangeBranch(ChangeBranchKind.Release, "release/2.7", new VersionLine(2, 7)), cells, [])]);
        await Assert.That(One(@in, @in)!.State).IsEqualTo(EnvironmentPresence.On);
        await Assert.That(Describe(One(@in, notIn))).IsEqualTo(Describe(new EnvironmentSummary(EnvironmentPresence.Partly, 1, 2, "release/2.7", [])));
        await Assert.That(One(notIn, unknown)!.State).IsEqualTo(EnvironmentPresence.Off);
        await Assert.That(One(EnvironmentCellState.NothingDeployed)!.State).IsEqualTo(EnvironmentPresence.Unknown);
        await Assert.That(One(EnvironmentCellState.Coming)!.State).IsEqualTo(EnvironmentPresence.Off);

        // Something unknown and nothing not in: never called "on" or "off".
        await Assert.That(One(@in, unknown)!.State).IsEqualTo(EnvironmentPresence.Unknown);
        await Assert.That(One()).IsNull();
        await Assert.That(WorkItemEnvironmentsRule.Summary([])).IsNull();
    }

    [Test]
    public async Task The_overall_line_names_each_kind_of_environment()
    {
        var line = WorkItemEnvironmentsRule.Overall(
        [
            new("Test", new EnvironmentSummary(EnvironmentPresence.On, 2, 2, "main")),
            new("Prod", new EnvironmentSummary(EnvironmentPresence.On, 2, 2, "main")),
            new("Staging", new EnvironmentSummary(EnvironmentPresence.Partly, 1, 2, "main")),
            new("Lab", new EnvironmentSummary(EnvironmentPresence.Off, 0, 2, "main")),
            new("Edge", new EnvironmentSummary(EnvironmentPresence.Unknown, 1, 2, "main")),
        ], "main");

        await Assert.That(line).IsEqualTo("On Test and Prod. Partly on Staging (1 of 2 pull requests into main). Not on Lab. Not known for Edge.");
        await Assert.That(WorkItemEnvironmentsRule.Overall([new("Test", null)], "main"))
            .IsEqualTo("No pull request of it is merged into main or a release branch yet, so it is on no environment.");
    }

    [Test]
    public async Task The_fields_disagree_when_they_say_otherwise_than_a_known_live_answer()
    {
        var item = Snapshot(Deployed(("Test", "v2.7.1"), ("Prod", "v2.7.1")));
        var notes = WorkItemEnvironmentsRule.Disagreements(item, _fields,
        [
            new("Test", new EnvironmentSummary(EnvironmentPresence.On, 1, 1)),
            new("Prod", new EnvironmentSummary(EnvironmentPresence.Off, 0, 1)),
            new("Staging", new EnvironmentSummary(EnvironmentPresence.On, 1, 1)),
            new("Lab", new EnvironmentSummary(EnvironmentPresence.On, 1, 1)),
        ]);

        await Assert.That(notes.Select(n => n.Note)).IsEquivalentTo(
        [
            "The work item says it is on Prod since v2.7.1, but the live check finds it is not there. (Custom.OnProd)",
            "The work item does not say it is on Staging, but the live check finds it there. (Custom.OnStaging)",
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // Unknown and pending never disagree; partly says so.
        await Assert.That(WorkItemEnvironmentsRule.Disagreements(item, _fields, [new("Prod", new EnvironmentSummary(EnvironmentPresence.Unknown, 0, 1))])).IsEmpty();
        await Assert.That(WorkItemEnvironmentsRule.Disagreements(item, _fields, [new("Prod", new EnvironmentSummary(EnvironmentPresence.Pending, 1, 1))])).IsEmpty();
        await Assert.That(WorkItemEnvironmentsRule.Disagreements(item, _fields, [new("Prod", new EnvironmentSummary(EnvironmentPresence.Partly, 1, 2))]).Single().Text)
            .Contains("only part of it");
    }

    [Test]
    public async Task What_an_environment_runs_is_its_counted_targets_newest_current_and_a_redeploy_takes_its_source_commit()
    {
        var profile = new ConnectionProfile(
            Environments: [new EnvironmentSettings("Test"), new EnvironmentSettings("Prod"), new EnvironmentSettings("Demo")],
            Deployments: new DeploymentSettings(
            [
                new DeployTarget("orders-api", "Test", [51], "deploy_test"),
                new DeployTarget("orders-api", "Prod", [51], "deploy_prod"),
                new DeployTarget("orders-api docs", "Test", [51], "deploy_test"),
                new DeployTarget("web", "Demo", [50], "deploy_demo"),
            ]),
            Versioning: new VersioningSettings("orders-api", "v{major}.{minor}.{patch}"));
        var list = new DeploymentList(
            [Run(9119, Holder), Run(9112, null), Run(9200, OtherHolder)],
            [new SourceRunSnapshot(9071, 51, "refs/tags/v2.6.1", OtherHolder.ToUpperInvariant())],
            DeploymentList.CurrentVersion);
        IReadOnlyList<TargetDeployments> targets =
        [
            Target(profile.Targets[0], Deployment(9112, redeployOf: 9071)),
            Target(profile.Targets[1], null),
            Target(profile.Targets[2], Deployment(9200)),
        ];

        var runs = WorkItemEnvironmentsRule.Runs(profile, targets, list);

        // Only orders-api's targets count (the docs target and web are not built from the versioned repository).
        await Assert.That(runs.Select(r => r.Environment)).IsEquivalentTo(["Test", "Prod"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(runs[0].Commit).IsEqualTo(OtherHolder);
        await Assert.That(runs[1].Current).IsNull();
        await Assert.That(WorkItemEnvironmentsRule.Applies(profile)).IsTrue();
        await Assert.That(WorkItemEnvironmentsRule.Applies(profile with { Versioning = null })).IsFalse();
        await Assert.That(WorkItemEnvironmentsRule.Applies(profile with { Deployments = null })).IsFalse();
    }

    [Test]
    public async Task A_failed_check_is_unknown_never_not_in()
    {
        var answer = await CheckAsync(
            [Change(ChangeStatus.Merged)],
            [new EnvironmentRun("Test", Deployment(9119), Holder), new EnvironmentRun("Prod", Deployment(9119), OtherHolder)],
            pair => pair.Holder == Holder ? true : throw new AdoApiException(AdoErrorKind.Server, "Azure DevOps answered with HTTP 500."));

        await Assert.That(answer.Changes[0].Cells.Select(c => c.State)).IsEquivalentTo(
            [EnvironmentCellState.In, EnvironmentCellState.Unknown], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(answer.Summaries[1]!.State).IsEqualTo(EnvironmentPresence.Unknown);
        await Assert.That(answer.Notes).Contains("1 check could not be read from Azure DevOps: its cell says not known; the next selection asks again.");
        await Assert.That(answer.Overall).IsEqualTo("On Test (since v2.7.1, run 20261209.1 or earlier). Not known for Prod.");
    }

    [Test]
    public async Task No_deployment_read_is_not_known_and_says_so()
    {
        var answer = await CheckAsync([Change(ChangeStatus.Merged)], [new EnvironmentRun("Demo", null, null)], _ => true);

        await Assert.That(answer.Changes[0].Cells.Single().State).IsEqualTo(EnvironmentCellState.NothingDeployed);
        await Assert.That(answer.Notes).Contains("What runs on Demo is not known: the runs read do not say.");
        await Assert.That(answer.Overall).IsEqualTo("Not known for Demo.");
        await Assert.That(answer.Requests).IsEqualTo(0);
    }

    [Test]
    public async Task The_checks_stop_at_thirty_new_ones_and_say_so_known_pairs_cost_nothing()
    {
        var changes = Enumerable.Range(0, 40).Select(i => Change(ChangeStatus.Merged) with { Commit = i.ToString("x40", System.Globalization.CultureInfo.InvariantCulture) }).ToList();
        var asked = 0;
        var answer = await CheckAsync(
            changes,
            [new EnvironmentRun("Test", Deployment(9119), Holder)],
            _ =>
            {
                asked++;
                return true;
            },
            known: pair => pair.Commit.EndsWith('0'));

        // 3 of the 40 commits end in 0 in hex (known: no request); 30 new ones are asked, the last 7 are unknown.
        await Assert.That(answer.Requests).IsEqualTo(CommitAncestry.MaxChecksPerSelection);
        await Assert.That(asked).IsEqualTo(33);
        await Assert.That(answer.CapReached).IsTrue();
        await Assert.That(answer.Changes.Count(c => c.Cells[0].State == EnvironmentCellState.Unknown)).IsEqualTo(7);
        await Assert.That(answer.Notes).Contains("Stopped after 30 checks, the most one selection makes: the cells not checked say not known.");
    }

    [Test]
    public async Task Open_pull_requests_are_not_checked_and_unreadable_links_are_noted()
    {
        var answer = await CheckAsync([Change(ChangeStatus.Open), Change(ChangeStatus.Open)], [new EnvironmentRun("Test", Deployment(9119), Holder)], _ => true, unreadable: 1);

        await Assert.That(answer.Changes.All(c => c.Cells.Count == 0)).IsTrue();
        await Assert.That(answer.Notes).IsEquivalentTo(
            ["1 git link is not a pull request or commit link (a branch link, say), so it is not counted."], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(answer.Overall).IsEqualTo("No pull request of it is merged into main or a release branch yet, so it is on no environment.");
        await Assert.That(answer.Requests).IsEqualTo(0);
    }

    private static Task<WorkItemEnvironments> CheckAsync(
        IReadOnlyList<WorkItemChange> changes,
        IReadOnlyList<EnvironmentRun> runs,
        Func<AncestryPair, bool> contains,
        Func<AncestryPair, bool>? known = null,
        int unreadable = 0) =>
        LoadWorkItemEnvironments.CheckAsync(
            Snapshot(null),
            changes,
            unreadable,
            runs,
            new ReleaseOutlook(_versioning, [], []),
            _fields,
            (pair, _) => Task.FromResult(contains(pair)),
            known ?? (_ => false),
            CancellationToken.None);

    private static GitArtifact PullRequestArtifact(int id) => new(GitArtifactKind.PullRequest, _project, _repository, null, id);

    private static WorkItemChange Change(ChangeStatus status) =>
        new(PullRequestArtifact(4785), status, status is ChangeStatus.Merged or ChangeStatus.Committed ? Merge : null, "Title", "release/2.7");

    private static string State(WorkItemChange change) =>
        EnvironmentChangeRow.StateText(
            new WorkItemChangeResult(change, WorkItemEnvironmentsRule.BranchOf(change, _versioning), WorkItemEnvironmentsRule.Counts(change, _versioning), false, null, null, []),
            "main");

    // The one-word form of each status, shown beside a title that has no room for the full state.
    [Test]
    [Arguments(ChangeStatus.Open, false, "open")]
    [Arguments(ChangeStatus.Open, true, "open")]
    [Arguments(ChangeStatus.Merged, false, "merged")]
    [Arguments(ChangeStatus.Merged, true, "port")]
    [Arguments(ChangeStatus.Abandoned, false, "abandoned")]
    [Arguments(ChangeStatus.NoMergeCommit, false, "not checked")]
    [Arguments(ChangeStatus.OtherProject, false, "other project")]
    [Arguments(ChangeStatus.OtherRepository, false, "other repo")]
    [Arguments(ChangeStatus.ReadFailed, false, "unread")]
    [Arguments(ChangeStatus.NotRead, false, "not read")]
    [Arguments(ChangeStatus.Committed, false, "")]
    public async Task The_short_state_is_one_word_for_each_status(ChangeStatus status, bool isPort, string expected)
    {
        var change = Change(status);
        var result = new WorkItemChangeResult(change, WorkItemEnvironmentsRule.BranchOf(change, _versioning), WorkItemEnvironmentsRule.Counts(change, _versioning), isPort, null, null, []);

        await Assert.That(EnvironmentChangeRow.ShortStateText(result)).IsEqualTo(expected);
    }

    private static Deployment Deployment(int run, int? redeployOf = null) =>
        new(run, "20261209.1", 51, "orders-api Deploy", DeployStageState.Succeeded, DateTimeOffset.UnixEpoch.AddDays(run), DateTimeOffset.UnixEpoch,
            "v2.7.1", new VersionNumber(2, 7, 1), redeployOf, 1, null, "Alex Example", null, null, "Deploy to Test", null);

    private static DeployRunSnapshot Run(int id, string? commit) =>
        new(id, 51, "orders-api Deploy", "x", RunState.Completed, "refs/tags/v2.7.1", commit, null, null, null, [], new Dictionary<string, string>(), "Alex Example");

    private static TargetDeployments Target(DeployTarget target, Deployment? current) =>
        new(target, null, current is null ? [] : [current], RunsNowOf.Known(current), [], null, current is null ? [] : [current], [], [], RollbackPolicy.Allowed, 10, []);

    private static IReadOnlyList<DeployedField> Deployed(params (string Environment, string Value)[] values) =>
        [.. values.Select(v => new DeployedField(v.Environment, _fields.Single(f => f.Environment == v.Environment).Field, v.Value, _profile.Environment(v.Environment)?.Colour))];

    private static WorkItemSnapshot Snapshot(IReadOnlyList<DeployedField>? deployed) =>
        new(4131, 1, "User Story", "Download invoices as PDF", "Ready to verify", null, null, null, null, null, string.Empty, false, Deployed: deployed);

    private static WorkItem WorkItem(params (string Field, object Value)[] fields) =>
        new(4131, 1, fields.ToDictionary(f => f.Field, f => Json(f.Value)), null);

    private static JsonElement Json(object value)
    {
        using var document = JsonDocument.Parse(value is string text ? $"\"{text}\"" : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!);
        return document.RootElement.Clone();
    }

    private static WorkItemRelation Relation(string rel, string url) => new(rel, url, null);

    private static string Describe(EnvironmentSummary? summary) => summary is null ? "none"
        : $"{summary.State} {summary.In}/{summary.Of} {summary.Branch} [{string.Join(",", summary.Open ?? [])}] {summary.Since?.RunId} {summary.SinceOrEarlier}";
}
