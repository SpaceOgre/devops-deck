using System.Net;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features.Deployments;

/// <summary>
/// The last look before a deployment is sent (<see cref="DeployLastLook"/>), and what a failed send means
/// (<see cref="SendFailure"/>), without a dialog: every app that deploys relies on them.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class DeployLastLookTests
{
    private const string OtherConnection = "Nothing was sent: the connection or its profile changed since this dialog opened. Start Deploy again.";

    [Test]
    public async Task Everything_is_looked_at_in_one_order_and_only_then_may_it_be_sent()
    {
        using var opened = await Opened.NewAsync();

        await Assert.That(await opened.LookAsync()).IsNull();

        await Assert.That(opened.Asked).IsEquivalentTo(["connection", "targets, right now", "source", "connection"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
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
        await Assert.That(opened.Asked.Count).IsEqualTo(4);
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
            (new TargetsRead([]), "Nothing was sent: what orders-api · Test runs now is not known, and was "),
            (new TargetsRead(With(prod with { Now = new NoSuccessRead() })), "Nothing was sent: what orders-api · Prod runs now is not known, and was v2.7.1 (run 9119)"),
            (new TargetsRead(With(prod with { UnknownRuns = [new UnknownRun(9200, "x")] })), "Nothing was sent: whether run 9200 deploys orders-api · Prod is not known"),
            (new TargetsRead(With(prod with { Incoming = [.. prod.Incoming, prod.Current! with { RunId = 9300, State = DeployStageState.Queued }] })), "Nothing was sent: orders-api · Prod has v2.7.1 queued (run 9300) since"),
        })
        {
            opened.Asked.Clear();
            await Assert.That((await opened.LookAsync(targets: targets))!).StartsWith(message);
            await Assert.That(opened.Asked).DoesNotContain("source");
        }

        // What the deployment does not reach is not compared.
        var web = opened.Targets.First(t => t.Target.App == "web");
        await Assert.That(await opened.LookAsync(targets: new TargetsRead(With(web with { Now = new NoSuccessRead() })))).IsNull();
    }

    [Test]
    public async Task What_is_deployed_having_changed_ends_it()
    {
        using var opened = await Opened.NewAsync();

        await Assert.That(await opened.LookAsync(source: SomethingChanged.Because("the tag has moved."))).IsEqualTo("Nothing was sent: the tag has moved.");
    }

    [Test]
    public async Task A_failure_says_nothing_was_started_only_when_azure_devops_refused()
    {
        using var opened = await Opened.NewAsync();
        string Unclear(string why) =>
            $"unclear: It is not known whether orders-api Deploy started a run: {why}. It may have started. Look at the pipeline's runs before sending it again; the dialog needs a new dry run first.";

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

        /// <summary>Why nothing may be sent, or null when it may; what is not given is as it was shown.</summary>
        public async Task<string?> LookAsync(Func<int, ActiveConnection?>? connection = null, TargetsAgain? targets = null, LastLook? source = null)
        {
            var asked = 0;
            return await DeployLastLook.RunAsync(
                Plan,
                () =>
                {
                    Asked.Add("connection");
                    asked++;
                    return connection is null ? Plan.Connection : connection(asked);
                },
                (now, _) =>
                {
                    Asked.Add(now ? "targets, right now" : "targets");
                    return Task.FromResult(targets ?? new TargetsRead(Targets));
                },
                _ =>
                {
                    Asked.Add("source");
                    return Task.FromResult(source ?? new NothingChanged());
                },
                CancellationToken.None) switch
            {
                NothingChanged => null,
                SomethingChanged changed => changed.Message,
            };
        }

        public void Dispose()
        {
            page.Dispose();
            test.Dispose();
            fixtures.Dispose();
        }
    }
}
