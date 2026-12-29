using System.Net;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// The last look before a deployment is sent (<see cref="DeployLastLook"/>), and what a failed send means
/// (<see cref="SendFailure"/>), without a dialog: every app that deploys relies on them.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeployLastLookTests
{
    private const string OtherConnection = "Nothing was sent: the connection or its profile changed since this was opened. Start Deploy again.";

    [Test]
    public async Task Everything_is_looked_at_in_one_order_and_only_then_may_it_be_sent()
    {
        using var opened = await Opened.NewAsync();

        await Assert.That(await opened.LookAsync()).IsNull();
        await Assert.That(opened.Asked).IsEquivalentTo(["connection", "targets, right now", "connection"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        opened.Asked.Clear();
        await Assert.That(await opened.LookAsync(plan: opened.BranchPlan())).IsNull();
        await Assert.That(opened.Asked).IsEquivalentTo(["connection", "targets, right now", "branch main", "connection"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task Another_connection_or_none_ends_it_before_anything_is_read()
    {
        using var opened = await Opened.NewAsync();
        var shown = opened.Plan.Connection;

        foreach (var now in new[] { null, new ActiveConnection(shown.Session, shown.Project, shown.ProjectId, shown.Team, shown.TeamId, shown.Profile with { }) })
        {
            opened.Asked.Clear();
            await Assert.That(await opened.LookAsync(connection: _ => now)).IsEqualTo(OtherConnection);
            await Assert.That(opened.Asked).IsEquivalentTo(["connection"]);
        }
    }

    [Test]
    public async Task A_connection_that_changes_while_it_looks_is_found_too()
    {
        using var opened = await Opened.NewAsync();

        await Assert.That(await opened.LookAsync(connection: asked => asked == 1 ? opened.Plan.Connection : null)).IsEqualTo(OtherConnection);
        await Assert.That(opened.Asked.Count).IsEqualTo(3);
    }

    [Test]
    public async Task What_runs_there_not_read_or_changed_ends_it_before_the_source()
    {
        using var opened = await Opened.NewAsync();
        var prod = opened.Targets.Single(t => t.Key == "orders-api/Prod");
        IReadOnlyList<TargetDeployments> With(TargetDeployments changed) => [.. opened.Targets.Select(t => t.Key == changed.Key ? changed : t)];

        foreach (var (targets, message) in new (TargetsAgain, string)[]
        {
            (new TargetsNotRead("No answer."), "Nothing was sent: what runs there now could not be compared again: No answer."),
            (new TargetsRead([.. opened.Targets.Where(t => t.Key != prod.Key)]), "Nothing was sent: what runs there now could not be compared again: orders-api · Prod is not among the deploy targets read."),
            (new TargetsRead(With(prod with { Now = new NoSuccessRead() })), "Nothing was sent: what orders-api · Prod runs now is not known, and was v2.7.1 (run 9119)"),
            (new TargetsRead(With(prod with { UnknownRuns = [new UnknownRun(9200, "x")] })), "Nothing was sent: whether run 9200 deploys orders-api · Prod is not known"),
            (new TargetsRead(With(prod with { Incoming = [.. prod.Incoming, prod.Current! with { RunId = 9300, State = DeployStageState.Queued }] })), "Nothing was sent: orders-api · Prod has v2.7.1 queued (run 9300) since"),
        })
        {
            opened.Asked.Clear();
            await Assert.That((await opened.LookAsync(targets: targets, plan: opened.BranchPlan()))!).StartsWith(message);
            await Assert.That(opened.Asked).DoesNotContain("branch main");
        }

        // What the deployment does not reach is not compared.
        var web = opened.Targets.First(t => t.Target.App == "web");
        await Assert.That(await opened.LookAsync(targets: new TargetsRead(With(web with { Now = new NoSuccessRead() })))).IsNull();
    }

    [Test]
    public async Task A_target_left_out_of_the_answer_was_not_compared_also_when_what_it_ran_was_not_known()
    {
        using var opened = await Opened.NewAsync();
        IReadOnlyList<TargetDeployments> unknown = [.. opened.Targets.Select(t => t with { Now = new NoSuccessRead(), Incoming = [], UnknownRuns = [] })];
        var plan = DeployPlanTests.Version(opened.Plan.Connection, unknown, "v9.9.9", [new("v9.9.9", new VersionNumber(9, 9, 9))]);

        await Assert.That(await opened.LookAsync(targets: new TargetsRead(unknown), plan: plan)).IsNull();
        await Assert.That(await opened.LookAsync(targets: new TargetsRead([]), plan: plan))
            .IsEqualTo("Nothing was sent: what runs there now could not be compared again: orders-api · Test is not among the deploy targets read.");
    }

    [Test]
    public async Task A_branch_is_read_again_and_must_be_at_the_commit_shown()
    {
        using var opened = await Opened.NewAsync();

        foreach (var (branch, message) in new (BranchAgain, string?)[]
        {
            (new BranchAt(DeployFromBranchTests.Main.ToUpperInvariant()), null),
            (new BranchAt(DeployFromBranchTests.Moved), "Nothing was sent: main has moved since the dry run, from 5d1e7a2 to 8a0b1c2. Start Deploy again to see the new commit and check it."),
            (new BranchGone(), "Nothing was sent: there is no branch main any more."),
            (new BranchNotRead("No answer."), "Nothing was sent: main could not be read again just before the send. No answer."),
        })
        {
            await Assert.That(await opened.LookAsync(branch: branch, plan: opened.BranchPlan())).IsEqualTo(message);
        }

        await Assert.That(await opened.LookAsync(cancelled: true, plan: opened.BranchPlan())).IsEqualTo("Nothing was sent: it was cancelled first.");
    }

    [Test]
    public async Task The_tag_of_a_version_whose_commit_was_shown_is_read_again()
    {
        using var opened = await Opened.NewAsync();
        var plan = opened.TaggedPlan();

        foreach (var (tag, message) in new (TagAgain, string?)[]
        {
            (new TagAt(DeployFromBranchTests.Main.ToUpperInvariant()), null),
            (new TagAt(DeployFromBranchTests.Moved), "Nothing was sent: v2.8.0 was moved since it was shown, from 5d1e7a2 to 8a0b1c2."),
            (new TagGone(), "Nothing was sent: there is no tag v2.8.0 any more."),
            (new TagNotRead("No answer."), "Nothing was sent: v2.8.0 could not be read again just before the send. No answer."),
        })
        {
            opened.Asked.Clear();
            await Assert.That(await opened.LookAsync(tag: tag, plan: plan)).IsEqualTo(message);
            await Assert.That(opened.Asked.Take(3)).IsEquivalentTo(["connection", "targets, right now", "tag v2.8.0"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        }

        await Assert.That(await opened.LookAsync(cancelled: true, plan: plan)).IsEqualTo("Nothing was sent: it was cancelled first.");
    }

    [Test]
    public async Task Other_targets_that_were_shown_are_compared_too()
    {
        using var opened = await Opened.NewAsync();
        var web = opened.Targets.First(t => t.Target.App == "web");
        TargetsAgain now = new TargetsRead([.. opened.Targets.Select(t => t.Key == web.Key ? t with { Now = new NoSuccessRead() } : t)]);

        await Assert.That(await opened.LookAsync(targets: now)).IsNull();
        await Assert.That((await opened.LookAsync(targets: now, others: [web]))!).StartsWith($"Nothing was sent: what web · {web.Target.Environment} runs now is not known");
        await Assert.That(await opened.LookAsync(others: [web])).IsNull();
    }

    [Test]
    public async Task What_else_a_run_deploys_is_what_the_profile_says_of_its_pipeline_and_parameters()
    {
        using var opened = await Opened.NewAsync();
        var target = opened.Targets.Single(t => t.Key == "orders-api/Test");
        var deploy = opened.Plan.Connection.Profile.Deployments!.Deploy!;
        var mode = DeploymentActionRules.Modes(deploy, "Test")[0];
        DeployPlan With(string part, bool isOn) => new(
            opened.Plan.Connection, target, opened.Targets, [], mode, new DeployChoice.OfVersion(new DeployVersion("v2.8.0", null)),
            [.. DeploymentActionRules.PartsOf(deploy, mode, target.Target, new Dictionary<string, bool> { [part] = isOn })]);

        // The docs of the same app are a target of their own, deployed only with their part.
        await Assert.That(With("includeDocs", true).OtherTargets(opened.Targets).Select(t => t.Key)).Contains("orders-api docs/Test");
        await Assert.That(With("includeDocs", false).OtherTargets(opened.Targets).Select(t => t.Key)).DoesNotContain("orders-api docs/Test");

        // Never one of its own, one of another pipeline, or one of an environment it does not reach.
        await Assert.That(With("includeDocs", true).OtherTargets(opened.Targets).All(t => t.Target.App == "orders-api docs")).IsTrue();
        var none = new DeployPlan(opened.Plan.Connection, target, opened.Targets, [], mode, new DeployChoice.None(), []);
        await Assert.That(none.OtherTargets(opened.Targets)).IsEmpty();
    }

    /// <summary>Another app's target gets the same lines as an environment of the app: taken back, not to be compared, on its way already.</summary>
    [Test]
    public async Task What_else_it_deploys_is_warned_of_as_its_own_is()
    {
        using var opened = await Opened.NewAsync();
        var docs = opened.Targets.Single(t => t.Key == "orders-api docs/Test");
        var web = opened.Targets.Single(t => t.Key == "web/Prod");
        var older = DeployPlanTests.Version(opened.Plan.Connection, opened.Targets, "v2.6.1", [new DeployVersion("v2.6.1", new VersionNumber(2, 6, 1))]);
        await Assert.That(older.WarningsFor([docs])).Contains("v2.6.1 is older than what orders-api docs on Test runs now (v2.7.1): this takes orders-api docs on Test back.");
        await Assert.That(older.WarningsFor([web]).Any(l => l.StartsWith("web on Prod is production. It runs ", StringComparison.Ordinal) && l.Contains("cannot be told", StringComparison.Ordinal))).IsTrue();
        await Assert.That(older.WarningsFor([opened.Targets.Single(t => t.Key == "orders-api/Test")]).Any(l => l.Contains("this run is queued as well", StringComparison.Ordinal))).IsTrue();
        await Assert.That(older.WarningsFor([])).IsEmpty();

        var prod = opened.Targets.Single(t => t.Key == "orders-api/Prod");
        var source = DeploymentActionRules.Sources(prod)[^1];
        var again = new RedeployPlan(opened.Plan.Connection, prod, opened.Run, source, [.. DeploymentActionRules.RedeployOf(prod.Target, opened.Plan.Connection.Profile)!.Parts!.Select(p => (p, true))]);
        await Assert.That(again.WarningsFor([docs])).Contains($"{source.Deployment.Label} is older than what orders-api docs on Test runs now (v2.7.1): this takes orders-api docs on Test back.");
        await Assert.That(again.WarningsFor([docs with { Now = new NoSuccessRead() }])).Contains($"What orders-api docs on Test runs now is not known: {source.Deployment.Label} may be older.");
    }

    [Test]
    public async Task Every_production_and_every_environment_not_known_can_be_asked_for_by_name()
    {
        using var opened = await Opened.NewAsync();
        var profile = opened.Plan.Connection.Profile;

        // To production in place of a known version: the desktop asks for no name, the stricter rule does.
        await Assert.That(opened.Plan.NamesAlways([])).IsEquivalentTo(["Prod"]);

        // Another app's target counts like its own, whatever environment it is on.
        var docs = DeploymentActionRules.Modes(profile.Deployments!.Deploy!, "Test").Single(m => m.Name == "Docs");
        var test = new DeployPlan(opened.Plan.Connection, opened.Targets.Single(t => t.Key == "orders-api/Test"), opened.Targets, [], docs, new DeployChoice.OfVersion(new DeployVersion("v2.8.0", null)), []);
        await Assert.That(test.NamesAlways([])).IsEmpty();
        await Assert.That(test.NamesAlways([opened.Targets.Single(t => t.Key == "web/Prod")])).IsEquivalentTo(["Prod"]);

        await Assert.That(With(profile with { Environments = [.. profile.EnvironmentList.Where(e => e.Name != "Demo")] })).IsEquivalentTo(["Prod", "Demo"]);
        await Assert.That(With(profile with { Environments = [.. profile.EnvironmentList.Select(e => e with { Production = false })] })).IsEquivalentTo(["Test", "Prod", "Demo"]);
        await Assert.That(With(profile with { Environments = [.. profile.EnvironmentList.Select(e => e with { Production = e.Name == "Other" }), new EnvironmentSettings("Live", Production: true)] })).IsEmpty();

        IReadOnlyList<string> With(ConnectionProfile other)
        {
            var shown = opened.Plan.Connection;
            return DeployPlanTests.Version(new ActiveConnection(shown.Session, shown.Project, shown.ProjectId, shown.Team, shown.TeamId, other), opened.Targets, "v2.8.0").NamesAlways([]);
        }
    }

    [Test]
    public async Task A_plan_with_a_problem_never_passes_and_nothing_is_read_for_it()
    {
        using var opened = await Opened.NewAsync();
        var connection = opened.Plan.Connection;
        var test = opened.Targets.Single(t => t.Key == "orders-api/Test");
        var web = opened.Targets.Single(t => t.Key == "web/Test");
        var deploy = connection.Profile.Deployments!.Deploy!;
        var mode = DeploymentActionRules.Modes(deploy, "Test")[0];
        IReadOnlyList<(DeployPart, bool)> off = [.. deploy.PartsOf(mode).Select(p => (p, false))];
        var version = new DeployChoice.OfVersion(new DeployVersion("v2.8.0", new VersionNumber(2, 8, 0)));
        var source = DeploymentActionRules.Sources(test)[0];
        IReadOnlyList<(DeployPart Part, bool IsOn)> again = [.. DeploymentActionRules.RedeployOf(test.Target, connection.Profile)!.Parts!.Select(p => (p, true))];
        var without = opened.Run(source.RunId)! with { Parameters = new Dictionary<string, string> { [again[0].Part.Parameter] = "false" } };
        var back = DeploymentActionRules.RollbackRuns(web).Single(d => d.RunId == 9105);

        foreach (var (plan, why) in new (DeploymentPlan, string)[]
        {
            (new DeployPlan(connection, test, opened.Targets, [], mode, version, off), "Choose at least one part to deploy"),
            (new DeployPlan(connection, test, opened.Targets, [], mode with { Environments = [] }, version, [.. deploy.PartsOf(mode).Select(p => (p, true))]), "The chosen mode deploys no environment"),
            (new RedeployPlan(connection, test, _ => without, source, again), $"{again[0].Part.Label} was off in run"),
            (new AppDeployPlan(connection, test, new AppDeploySettings("orders-api", 51, []), opened.Targets), "The app's own pipeline deploys no environment"),
            (RollBack(web, opened.Run(back.RunId)! with { Status = RunState.Running }), $"Run {back.RunId} has not finished"),
            (RollBack(web with { Rollback = RollbackPolicy.RefusedByProfile }, opened.Run(back.RunId)), "The profile says rollback: false for web · Test."),
        })
        {
            await Assert.That(plan.Problem ?? "none").StartsWith(why);
            await Assert.That(await opened.LookAsync(plan: plan)).IsEqualTo($"Nothing was sent: {plan.Problem}");
            await Assert.That(opened.Asked).IsEmpty();
        }

        RollBackPlan RollBack(TargetDeployments target, DeployRunSnapshot? read) => new(connection, target, opened.Targets, _ => read, back);
    }

    [Test]
    public async Task Only_an_answer_that_names_a_run_is_a_run_started()
    {
        using var opened = await Opened.NewAsync();

        foreach (var (answer, message) in new (PipelineRun?, string)[]
        {
            (new PipelineRun(9150, null, PipelineRunState.InProgress, null, null), "started 9150"),
            (new PipelineRun(0, null, PipelineRunState.InProgress, null, null), "It is not known whether orders-api Deploy started a run: Azure DevOps accepted it but named no run. It may have started. Look at the pipeline's runs before you send it again; it needs a new dry run first."),
            (null, "It is not known whether orders-api Deploy started a run: Azure DevOps accepted it but named no run. It may have started. Look at the pipeline's runs before you send it again; it needs a new dry run first."),
        })
        {
            await Assert.That(Text(RunAnswer.Of(answer, opened.Plan))).IsEqualTo(message);
        }

        static string Text(RunAnswer means) => means switch
        {
            RunStarted started => $"started {started.Run.Id}",
            MayHaveStarted unclear => unclear.Message,
        };
    }

    [Test]
    public async Task A_failure_says_nothing_was_started_only_when_azure_devops_refused()
    {
        using var opened = await Opened.NewAsync();
        string Unclear(string why) =>
            $"unclear: It is not known whether orders-api Deploy started a run: {why}. It may have started. Look at the pipeline's runs before you send it again; it needs a new dry run first.";

        foreach (var (error, message) in new (Exception, string)[]
        {
            (Answer(HttpStatusCode.BadRequest), "nothing: Nothing was started. Refused."),
            (Answer(HttpStatusCode.Unauthorized), "nothing: Nothing was started. Refused."),
            (Answer(HttpStatusCode.Forbidden), "nothing: Nothing was started. Refused."),
            (Answer(HttpStatusCode.TooManyRequests), "nothing: Nothing was started. Refused."),
            (new AdoApiException(AdoErrorKind.SignInRequired, "Sign in.", HttpStatusCode.NonAuthoritativeInformation), "nothing: Nothing was started. Sign in."),
            (Answer(null), Unclear("no answer came back")),
            (Answer(HttpStatusCode.OK), Unclear("Azure DevOps accepted it, but its answer could not be read")),
            (Answer(HttpStatusCode.RequestTimeout), Unclear("the request timed out")),
            (Answer(HttpStatusCode.BadGateway), Unclear("Azure DevOps answered with an error of its own (HTTP 502)")),
            (new OperationCanceledException(), Unclear("the answer was not read to its end")),
            (new InvalidOperationException("secret"), Unclear("the request failed unexpectedly (InvalidOperationException)")),
        })
        {
            await Assert.That(SendFailure.Of(error, opened.Plan) switch
            {
                NothingStarted nothing => $"nothing: {nothing.Message}",
                MayHaveStarted unclear => $"unclear: {unclear.Message}",
            }).IsEqualTo(message);
        }

        static AdoApiException Answer(HttpStatusCode? status) => new(AdoErrorKind.Unexpected, "Refused.", status);
    }

    /// <summary>v2.8.0 chosen for Test, Prod and Demo on the fixtures, and a look that notes what it is asked.</summary>
    private sealed class Opened(DefaultFixtures fixtures, TestServices test, DeploymentsViewModel page, DeployPlan plan) : IDisposable
    {
        public static async Task<Opened> NewAsync()
        {
            var fixtures = new DefaultFixtures();
            var test = fixtures.Services();
            var page = await DeploymentActionsTests.OpenAsync(test);
            return new Opened(fixtures, test, page, DeployPlanTests.Version(test.Services.Connection.Primary!, page.Targets.Lists!.Targets, "v2.8.0"));
        }

        public DeployPlan Plan { get; } = plan;

        public IReadOnlyList<TargetDeployments> Targets { get; } = page.Targets.Lists!.Targets;

        public List<string> Asked { get; } = [];

        public DeployRunSnapshot? Run(int id) => page.Targets.Lists!.Value!.Runs.FirstOrDefault(r => r.Id == id);

        /// <summary>main at its commit chosen for the same environments.</summary>
        public DeployPlan BranchPlan()
        {
            var target = Targets.Single(t => t.Key == "orders-api/Test");
            var deploy = Plan.Connection.Profile.Deployments!.Deploy!;
            var mode = DeploymentActionRules.Modes(deploy, "Test")[0] with { Ref = DeployMode.AnyRef, Branches = ["main"] };
            return new DeployPlan(
                Plan.Connection,
                target,
                Targets,
                [],
                mode,
                new DeployChoice.OfBranch(new DeployBranch("main", DeployFromBranchTests.Main), null, null),
                DeploymentActionRules.PartsOf(deploy, mode, target.Target, new Dictionary<string, bool>()));
        }

        /// <summary>v2.8.0 with the commit its tag named.</summary>
        public DeployPlan TaggedPlan()
        {
            var target = Targets.Single(t => t.Key == "orders-api/Test");
            var deploy = Plan.Connection.Profile.Deployments!.Deploy!;
            var mode = DeploymentActionRules.Modes(deploy, "Test")[0];
            return new DeployPlan(
                Plan.Connection,
                target,
                Targets,
                [],
                mode,
                new DeployChoice.OfVersion(new DeployVersion("v2.8.0", new VersionNumber(2, 8, 0), DeployFromBranchTests.Main)),
                DeploymentActionRules.PartsOf(deploy, mode, target.Target, new Dictionary<string, bool>()));
        }

        /// <summary>Why nothing may be sent, or null when it may; what is not given is as it was shown.</summary>
        public async Task<string?> LookAsync(
            Func<int, ActiveConnection?>? connection = null,
            TargetsAgain? targets = null,
            BranchAgain? branch = null,
            bool cancelled = false,
            DeploymentPlan? plan = null,
            TagAgain? tag = null,
            IReadOnlyList<TargetDeployments>? others = null)
        {
            var reads = new Reads(Asked, connection ?? (_ => Plan.Connection), targets ?? new TargetsRead(Targets), branch ?? new BranchAt(DeployFromBranchTests.Main), tag ?? new TagAt(DeployFromBranchTests.Main), cancelled);
            return await DeployLastLook.RunAsync(plan ?? Plan, reads, CancellationToken.None, others) switch
            {
                NothingChanged => null,
                SomethingChanged changed => changed.Message,
            };
        }

        private sealed class Reads(List<string> asked, Func<int, ActiveConnection?> connection, TargetsAgain targets, BranchAgain branch, TagAgain tag, bool cancelled) : IDeploymentReads
        {
            private int _connections;

            public ActiveConnection? Connection
            {
                get
                {
                    asked.Add("connection");
                    return connection(++_connections);
                }
            }

            public Task<TargetsAgain> TargetsAsync(bool readNow, CancellationToken cancellationToken)
            {
                asked.Add(readNow ? "targets, right now" : "targets");
                return Task.FromResult(targets);
            }

            public Task<BranchAgain> BranchAsync(string name, CancellationToken cancellationToken)
            {
                asked.Add($"branch {name}");
                return cancelled ? throw new OperationCanceledException() : Task.FromResult(branch);
            }

            public Task<RunAgain> RunAsync(int run, CancellationToken cancellationToken) => throw new InvalidOperationException("Only a roll back has an earlier run.");

            public Task<TagAgain> TagAsync(string name, CancellationToken cancellationToken)
            {
                asked.Add($"tag {name}");
                return cancelled ? throw new OperationCanceledException() : Task.FromResult(tag);
            }
        }

        public void Dispose()
        {
            page.Dispose();
            test.Dispose();
            fixtures.Dispose();
        }
    }
}
