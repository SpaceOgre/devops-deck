using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.Sync;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using Microsoft.Extensions.Time.Testing;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Settings.ProfileEditor;

/// <summary>
/// The profile editor's pick lists: read once when a form that needs them opens, kept for the session, read again after a
/// failure; a value the list lacks is a warning beside the field, never a block; an unreadable list is one quiet line.
/// </summary>
public class ProfilePickListsTests
{
    private static readonly PickOption _deploy = new("51", "orders-api Deploy", "#51");
    private static readonly PickOption _redeploy = new("53", "orders-api Redeploy", "#53");

    [Test]
    public async Task A_list_is_read_once_and_again_only_when_a_form_opens_after_a_failure()
    {
        var source = new FakeSource { Pipelines = new PickLoad([], "Azure DevOps did not answer.") };
        var lookups = new ProfileLookups(source, new FakeTimeProvider());

        await Assert.That(lookups.Pipelines.Reads).IsEqualTo(0);
        lookups.Pipelines.LoadForForm();
        await lookups.Pipelines.Loaded;
        await Assert.That(source.PipelineReads).IsEqualTo(1);

        // A field's list opened again, and typing in it, never read a failed list again (point 5).
        var field = new PickField(lookups.Pipelines, _ => { }, "the project's pipelines", idOf: "pipeline");
        field.IsDropDownOpen = true;
        field.IsDropDownOpen = false;
        field.Open();
        field.Text = "5";
        field.Query = "orders";
        await Assert.That(source.PipelineReads).IsEqualTo(1);
        await Assert.That(lookups.Pipelines.Note).IsEqualTo("Could not read the pipelines: Azure DevOps did not answer. Type the value: it is kept as typed. The list is read again when this form next opens.");
        await Assert.That(lookups.Pipelines.CanWarn).IsFalse();

        source.Pipelines = new PickLoad([_deploy, _redeploy]);
        lookups.Pipelines.LoadForForm();
        await lookups.Pipelines.Loaded;
        lookups.Pipelines.LoadForForm();
        lookups.Pipelines.EnsureLoaded();
        await lookups.Pipelines.Loaded;
        await Assert.That(source.PipelineReads).IsEqualTo(2);
        await Assert.That(lookups.Pipelines.Note).IsNull();
        await Assert.That(lookups.Pipelines.Options).IsEquivalentTo([_deploy, _redeploy], CollectionOrdering.Matching);
        await Assert.That(source.OtherReads).IsEqualTo(0);
    }

    [Test]
    public async Task A_form_opened_again_while_its_list_is_read_starts_no_second_read()
    {
        var answer = new TaskCompletionSource<PickLoad>();
        var reads = 0;
        var list = new PickList("pipelines", _ => { reads++; return answer.Task; }, new FakeTimeProvider());

        list.EnsureLoaded();
        await Assert.That(list.IsLoading).IsTrue();
        await Assert.That(list.Note).IsEqualTo("Reading the pipelines…");
        list.EnsureLoaded();
        answer.SetResult(new PickLoad([_deploy]));
        await list.Loaded;

        await Assert.That(reads).IsEqualTo(1);
        await Assert.That(list.IsLoading).IsFalse();
        await Assert.That(list.Options).Count().IsEqualTo(1);
    }

    [Test]
    public async Task A_read_that_throws_is_a_failure_line_too()
    {
        var source = new FakeSource { Throws = new AdoApiException(AdoErrorKind.Forbidden, "The request was not allowed (403).") };
        var lookups = new ProfileLookups(source, new FakeTimeProvider());

        lookups.Repositories.EnsureLoaded();
        await lookups.Repositories.Loaded;

        await Assert.That(lookups.Repositories.Failure).IsEqualTo("The request was not allowed (403).");
        await Assert.That(lookups.Repositories.Options).IsEmpty();
    }

    [Test]
    public async Task A_field_shows_the_name_of_a_known_value_and_warns_of_an_unknown_one_without_blocking_it()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 9, 41, 0, TimeSpan.Zero));
        var source = new FakeSource { Pipelines = new PickLoad([_deploy, _redeploy]) };
        var lookups = new ProfileLookups(source, time);
        var written = new List<string>();
        var field = new PickField(lookups.Pipelines, written.Add, "the project's pipelines");
        field.Load("51");

        // Before the list is read nothing is known: no hint, no warning.
        await Assert.That(field.Hint).IsNull();
        await Assert.That(field.Warning).IsNull();
        await Assert.That(written).IsEmpty();

        field.IsDropDownOpen = true;
        await lookups.Pipelines.Loaded;
        await Assert.That(field.Hint).IsEqualTo("orders-api Deploy");
        await Assert.That(field.Matches).Count().IsEqualTo(2);

        field.Text = "77";
        var at = time.GetUtcNow().ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        await Assert.That(field.Warning).IsEqualTo($"Not among the project's pipelines read at {at}: kept as typed. Check it, or the list is out of date.");
        await Assert.That(field.Hint).IsNull();
        await Assert.That(written).IsEquivalentTo(["77"]);

        // A list read before the pipeline existed (stale): the value still stands, with the warning.
        field.Text = "53";
        await Assert.That(field.Warning).IsNull();
        await Assert.That(written).IsEquivalentTo(["77", "53"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_pipeline_field_stores_only_an_id_and_a_name_typed_becomes_its_id_when_it_is_exactly_one()
    {
        var source = new FakeSource { Pipelines = new PickLoad([_deploy, _redeploy, new("50", "web Deploy", "#50")]) };
        var lookups = new ProfileLookups(source, new FakeTimeProvider());
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new DeploymentsForm(draft, lookups);
        form.Opened();
        await lookups.Pipelines.Loaded;
        var first = form.Slots[0].Target!.Pipelines[0].Field;
        string Pipelines() => draft.Root!["deployments"]!["targets"]![0]!["pipelines"]!.ToJsonString();

        // Typing a name only filters: the id stays in the draft, and the field says so.
        foreach (var typed in new[] { "o", "or", "orders" })
        {
            first.Text = typed;
            first.Query = typed;
        }

        await Assert.That(Pipelines()).IsEqualTo("[51,53]");
        await Assert.That(first.Warning).IsEqualTo("\u201Corders\u201D is not a pipeline id: pick it from the list, or type its id. The profile keeps pipeline 51 until then.");

        // Closing the list with a name that is no one pipeline's keeps the stored id.
        first.IsDropDownOpen = true;
        first.IsDropDownOpen = false;
        await Assert.That(Pipelines()).IsEqualTo("[51,53]");

        // A name that is exactly one pipeline's (any case) becomes its id when the list closes.
        first.IsDropDownOpen = true;
        first.Text = "WEB deploy";
        first.IsDropDownOpen = false;
        await Assert.That(first.Text).IsEqualTo("50");
        await Assert.That(Pipelines()).IsEqualTo("[50,53]");
        await Assert.That(first.Warning).IsNull();

        // A typed number is written as typed; Deploy's and Redeploy's pipelines store ids the same way.
        first.Text = "77";
        await Assert.That(Pipelines()).IsEqualTo("[77,53]");
        form.Deploy.Pipeline.Text = "orders";
        await Assert.That((int)draft.Root!["deployments"]!["deploy"]!["pipeline"]!).IsEqualTo(51);
        form.Redeploy.Pipeline.Text = "orders-api";
        await Assert.That((int)draft.Root!["deployments"]!["redeploy"]!["pipeline"]!).IsEqualTo(53);
        form.Redeploy.Pipeline.Commit();
        await Assert.That((int)draft.Root!["deployments"]!["redeploy"]!["pipeline"]!).IsEqualTo(53);
        await Assert.That(draft.Problems).IsEmpty();
    }

    [Test]
    public async Task The_stages_are_read_again_when_a_form_opens_while_none_were_seen()
    {
        var source = new FakeSource();
        var lookups = new ProfileLookups(source, new FakeTimeProvider());

        lookups.Stages.LoadForForm();
        await lookups.Stages.Loaded;
        await Assert.That(lookups.Stages.Options).IsEmpty();

        // The Deployments page read later in the session: the next opening of the form finds its stages (no request).
        source.Stages = new PickLoad([new("deploy_test", "deploy_test", "#51", "51")]);
        lookups.Stages.EnsureLoaded();
        await Assert.That(lookups.Stages.Reads).IsEqualTo(1);
        lookups.Stages.LoadForForm();
        await lookups.Stages.Loaded;
        await Assert.That(lookups.Stages.Options.Select(o => o.Value)).IsEquivalentTo(["deploy_test"]);
        lookups.Stages.LoadForForm();
        await Assert.That(lookups.Stages.Reads).IsEqualTo(2);
    }

    [Test]
    public async Task Typing_filters_by_name_value_or_detail_and_open_shows_every_option()
    {
        var source = new FakeSource { Pipelines = new PickLoad([_deploy, _redeploy, new("50", "web Deploy", "#50")]) };
        var lookups = new ProfileLookups(source, new FakeTimeProvider());
        var field = new PickField(lookups.Pipelines, _ => { }, "the project's pipelines");
        lookups.Pipelines.EnsureLoaded();
        await lookups.Pipelines.Loaded;

        field.Query = "orders";
        await Assert.That(field.Matches.Select(m => m.Value)).IsEquivalentTo(["51", "53"], CollectionOrdering.Matching);
        field.Query = "#50";
        await Assert.That(field.Matches.Select(m => m.Value)).IsEquivalentTo(["50"]);
        field.Query = "REDEPLOY";
        await Assert.That(field.Matches.Select(m => m.Value)).IsEquivalentTo(["53"]);

        field.Open();
        await Assert.That(field.IsDropDownOpen).IsTrue();
        await Assert.That(field.Query).IsEmpty();
        await Assert.That(field.Matches).Count().IsEqualTo(3);
    }

    [Test]
    public async Task An_unreadable_list_never_warns_and_says_why_under_the_field()
    {
        var source = new FakeSource { Fields = new PickLoad([], "Azure DevOps did not answer.") };
        var lookups = new ProfileLookups(source, new FakeTimeProvider());
        var field = new PickField(lookups.WorkItemFields, _ => { }, "the project's work item fields");
        field.Load("Custom.Anything");

        lookups.WorkItemFields.EnsureLoaded();
        await lookups.WorkItemFields.Loaded;

        await Assert.That(field.Warning).IsNull();
        await Assert.That(field.Note).IsEqualTo("Could not read the work item fields: Azure DevOps did not answer. Type the value: it is kept as typed. The list is read again when this form next opens.");
        field.Text = "Custom.Other";
        await Assert.That(field.Text).IsEqualTo("Custom.Other");
    }

    [Test]
    public async Task Without_a_list_a_field_is_plain_text()
    {
        var written = new List<string>();
        var field = new PickField(null, written.Add, "the project's repositories");

        field.Text = "orders-api";
        field.Open();

        await Assert.That(field.HasList).IsFalse();
        await Assert.That(field.Warning).IsNull();
        await Assert.That(field.Note).IsNull();
        await Assert.That(written).IsEquivalentTo(["orders-api"]);
    }

    [Test]
    public async Task A_stage_list_offers_only_the_stages_of_the_targets_pipelines()
    {
        var source = new FakeSource
        {
            Stages = new PickLoad(
            [
                new("deploy_test", "deploy_test", "Deploy to Test · #51", "51"),
                new("deploy_prod", "deploy_prod", "Deploy to Prod · #51", "51"),
                new("deploy_test", "deploy_test", "#50", "50"),
            ]),
        };
        var lookups = new ProfileLookups(source, new FakeTimeProvider());
        var draft = ProfileSamples.Draft(DeploymentsFormTests.Full);
        using var form = new DeploymentsForm(draft, lookups);
        form.Opened();
        await lookups.Stages.Loaded;
        await lookups.Pipelines.Loaded;

        var test = form.Slots[0].Target!;
        await Assert.That(test.Stage.Matches.Select(m => m.Detail ?? string.Empty)).IsEquivalentTo(["Deploy to Test · #51", "Deploy to Prod · #51"], CollectionOrdering.Matching);
        await Assert.That(test.Stage.Warning).IsNull();

        test.Pipelines[0].Field.Text = "99";
        test.Pipelines[1].RemoveCommand.Execute(null);
        await Assert.That(test.Stage.Matches).IsEmpty();
        await Assert.That(test.Stage.Note).IsEqualTo("No stages seen in runs for this yet: type it.");
        await Assert.That(test.Stage.Warning).IsNull();
    }

    [Test]
    public async Task The_stages_seen_come_from_the_stored_deploy_runs_with_no_request()
    {
        using var fixtures = new DefaultFixtures();
        var connection = fixtures.Connection;
        await Assert.That(await DeploymentStagesSeen.ReadAsync(connection, fixtures.Snapshots)).IsEmpty();

        var list = await LoadDeployments.RunAsync(connection, null, CancellationToken.None);
        await fixtures.Snapshots.SetAsync(connection.CacheKey, LoadDeployments.SourceKey(connection), list, fixtures.Time.GetUtcNow(), DeploymentsJsonContext.Default.DeploymentList);
        var before = fixtures.Requests.Count;

        var seen = await DeploymentStagesSeen.ReadAsync(connection, fixtures.Snapshots);

        await Assert.That(fixtures.Requests.Count).IsEqualTo(before);
        await Assert.That(seen.Select(s => $"{s.Pipeline}/{s.Identifier}")).Contains("51/deploy_test");

        // A run found only through a pending approval (9129, the hotfix waiting at Prod, which no runs list has) is stored
        // with the others since the waiting runs count, so its stages are offered too.
        var waiting = list.Runs.Single(r => r.Id == 9129);
        await Assert.That(waiting.Stages ?? []).IsNotEmpty();
        foreach (var stage in (waiting.Stages ?? []).Where(st => !string.IsNullOrWhiteSpace(st.Identifier)))
        {
            await Assert.That(seen.Select(s => $"{s.Pipeline}/{s.Identifier}")).Contains($"{waiting.DefinitionId}/{stage.Identifier}", StringComparer.OrdinalIgnoreCase);
        }

        await Assert.That(seen.Select(s => $"{s.Pipeline}/{s.Identifier}")).IsEquivalentTo(seen.Select(s => $"{s.Pipeline}/{s.Identifier}").Distinct(StringComparer.OrdinalIgnoreCase));
    }

    [Test]
    public async Task The_pipelines_say_why_a_read_failed_and_forget_it_once_one_works()
    {
        using var test = new TestServices(SampleJson.Organisation().Status("Sample%20Project/_apis/build/definitions", System.Net.HttpStatusCode.InternalServerError));
        SampleConnection.Seed(test);
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Current!;
        var definitions = new PipelineDefinitions(connection, test.Snapshots, test.Time);

        await Assert.That(await definitions.GetAsync([], CancellationToken.None)).IsEmpty();
        await Assert.That(definitions.LastFailure).IsNotNull();

        test.Handler.Json("Sample%20Project/_apis/build/definitions", """{"count":1,"value":[{"id":51,"name":"orders-api Deploy"}]}""");
        test.Time.Advance(DailyList.MissingRetry);
        var read = await definitions.GetAsync([51], CancellationToken.None);

        await Assert.That(read.Select(d => d.Name)).IsEquivalentTo(["orders-api Deploy"]);
        await Assert.That(definitions.LastFailure).IsNull();
    }

    private sealed class FakeSource : IProfileLookupSource
    {
        public PickLoad Pipelines { get; set; } = new([]);

        public PickLoad Repositories { get; set; } = new([]);

        public PickLoad Fields { get; set; } = new([]);

        public PickLoad Stages { get; set; } = new([]);

        public Exception? Throws { get; set; }

        public int PipelineReads { get; private set; }

        public int OtherReads { get; private set; }

        public Task<PickLoad> PipelinesAsync(CancellationToken cancellationToken)
        {
            PipelineReads++;
            return Answer(Pipelines);
        }

        public Task<PickLoad> RepositoriesAsync(CancellationToken cancellationToken)
        {
            OtherReads++;
            return Answer(Repositories);
        }

        public Task<PickLoad> WorkItemFieldsAsync(CancellationToken cancellationToken)
        {
            OtherReads++;
            return Answer(Fields);
        }

        public Task<PickLoad> StagesAsync(CancellationToken cancellationToken)
        {
            OtherReads++;
            return Answer(Stages);
        }

        private Task<PickLoad> Answer(PickLoad load) => Throws is { } exception ? Task.FromException<PickLoad>(exception) : Task.FromResult(load);
    }
}
