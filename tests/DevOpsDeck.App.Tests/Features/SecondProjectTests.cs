using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Access;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Panes;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Features;

/// <summary>
/// Pages and tabs of a project that is not the primary one: what they start is sent to their own project, and is still
/// refused once that project's connection was really changed under the open dialog.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class SecondProjectTests
{
    // The default fixtures' project, which stands second here.
    private const string Own = "https://dev.azure.com/fabrikam-sample/Sample%20Project/_apis/pipelines/";

    private static readonly string[] _places = ["tab", "my work", "runs", "pipelines"];
    private static readonly string[] _changes = ["nothing", "added", "token", "removed"];

    [Test]
    [MethodDataSource(nameof(RunNewCases))]
    public async Task Run_new_goes_to_the_runs_own_project_until_its_connection_changed(string from, string change)
    {
        using var two = new TwoProjects();
        using var test = two.Services(defaultIsSecond: true);
        var connection = test.Services.Connection.Projects[1];
        var (owner, start) = await OpenAsync(from, connection, test);
        using var _ = owner;
        await Assert.That(start()).IsTrue();
        var form = (RunPipelineForm)(await test.Services.Actions.WhenConfirmingAsync()).Form!;
        await Assert.That(form.Problem).IsNull();
        await Assert.That(test.Services.Actions.Pending!.ShownProject).IsEqualTo("Project: Sample Project");
        await CheckAsync(form);
        await Assert.That(test.Services.Actions.CanConfirm).IsTrue();

        await ChangeAsync(change, test, two);

        if (change is "nothing" or "added")
        {
            test.Services.Actions.Confirm();
            await Assert.That(await test.Services.Actions.LastRun).IsEqualTo(ActionOutcome.Sent);
            await Assert.That(Sent(two).Count).IsEqualTo(2);
        }
        else
        {
            await Assert.That(form.Problem!).StartsWith("The connection changed since this dialog opened");
            await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionFailedException>();
            await Assert.That(Sent(two).Single().Body).Contains("previewRun");
        }

        await Assert.That(Sent(two).All(s => s.Uri.StartsWith(Own, StringComparison.Ordinal))).IsTrue();
        await Assert.That(two.SecondCapture.Bodies.Where(b => b.Uri.Contains("/_apis/pipelines/", StringComparison.Ordinal))).IsEmpty();
    }

    public static IEnumerable<(string From, string Change)> RunNewCases() =>
        _places.SelectMany(place => _changes.Select(change => (place, change)));

    [Test]
    [Arguments("redeploy", "nothing")]
    [Arguments("redeploy", "added")]
    [Arguments("redeploy", "token")]
    [Arguments("redeploy", "removed")]
    [Arguments("deploy", "nothing")]
    [Arguments("deploy", "token")]
    [Arguments("deploy", "removed")]
    public async Task A_deploy_goes_to_the_targets_own_project_until_its_connection_changed(string action, string change)
    {
        using var two = new TwoProjects();
        using var test = two.Services(defaultIsSecond: true);
        using var page = new DeploymentsViewModel(test.Services.Connection.Projects[1], test.Services);
        page.OnShown();
        await page.WhenLoadedAsync();
        var form = await DeploymentsStartAsync(test, page, action);
        await Assert.That(test.Services.Actions.Pending!.ShownProject).IsEqualTo("Project: Sample Project");
        await CheckAsync(form);
        await Assert.That(form.IsReady).IsTrue();

        await ChangeAsync(change, test, two);

        if (change is "nothing" or "added")
        {
            await form.SendAsync(CancellationToken.None);
            await Assert.That(Sent(two).Count).IsEqualTo(2);
        }
        else
        {
            var stopped = await Assert.That(async () => await form.SendAsync(CancellationToken.None)).Throws<ActionNotSentException>();
            await Assert.That(stopped!.Message).StartsWith("Nothing was sent: the connection or its profile changed since this dialog opened.");
            await Assert.That(Sent(two).Single().Body).Contains("previewRun");
        }

        await Assert.That(Sent(two).All(s => s.Uri.StartsWith(Own, StringComparison.Ordinal))).IsTrue();
        test.Services.Actions.Cancel();
    }

    /// <summary>
    /// Both projects have a profile, with a target of the same name and one the other lacks: each page and dialog holds its
    /// own project's only, and so does what a rerun or an approval is judged by.
    /// </summary>
    [Test]
    public async Task A_deploy_offers_only_its_own_projects_targets()
    {
        using var two = new TwoProjects();
        using var test = two.Services(defaultIsSecond: true);
        var service = test.Services.Connection;
        await Assert.That(service.ApplyProfile(
            new ConnectionProfile(
                Environments: [new EnvironmentSettings("Test"), new EnvironmentSettings("Ledger only")],
                Deployments: new DeploymentSettings([new DeployTarget("orders-api", "Test", [71], "Deploy"), new DeployTarget("ledger", "Ledger only", [71], "Deploy")])),
            null)).IsTrue();
        var (first, second) = (service.Projects[0], service.Projects[1]);
        using var firstPage = new DeploymentsViewModel(first, test.Services);
        using var secondPage = new DeploymentsViewModel(second, test.Services);
        firstPage.OnShown();
        secondPage.OnShown();
        await firstPage.WhenLoadedAsync();
        await secondPage.WhenLoadedAsync();

        await Assert.That(Targets(first)).IsEquivalentTo(["orders-api/Test", "ledger/Ledger only"]);
        await Assert.That(Targets(second)).IsEquivalentTo(second.Profile.Targets.Select(t => t.Key));
        await Assert.That(Targets(second)).DoesNotContain("ledger/Ledger only");
        await Assert.That(secondPage.StartAction("select-target:ledger/Ledger only")).IsFalse();
        await Assert.That(firstPage.StartAction("select-target:orders-api/Prod")).IsFalse();

        // The target both have: the dialog is the second project's, pipeline and all.
        var form = await DeploymentsStartAsync(test, secondPage, "redeploy");
        await CheckAsync(form);
        await Assert.That(form.Details).Contains("Sample%20Project");
        await Assert.That(form.Details).DoesNotContain("Billing%20Engine");
        await Assert.That(form.Details).DoesNotContain("/pipelines/71/");
        test.Services.Actions.Cancel();
        await test.Services.Actions.LastRun;

        string[] Targets(ActiveConnection of)
        {
            using var lease = DeploymentLists.Acquire(of, test.Sync);
            return [.. lease.Value.Targets.Select(t => t.Target.Key)];
        }
    }

    [Test]
    public async Task With_one_project_a_dialog_names_none()
    {
        using var test = new DefaultFixtures().Services();
        test.Services.Connection.LoadSaved();
        var connection = test.Services.Connection.Primary!;
        var asking = test.Services.Actions.RunAsync(ActionRequest.ForQuestion("Late?", "Late.", "Late", "Send").On(connection));

        await Assert.That(test.Services.Actions.Pending!.ShownProject).IsNull();
        test.Services.Actions.Cancel();
        await asking;
    }

    [Test]
    public async Task An_item_that_is_refused_opens_in_its_own_project_in_the_browser()
    {
        using var two = new TwoProjects();
        using var test = two.Services();
        var builder = new ShellBuilder();
        DevOpsDeck.App.Shell.Features.RegisterAll(builder);
        var refusals = new ItemRefusals(builder.Registry, test.Services);
        two.SecondCapture.Status = (_, _) => System.Net.HttpStatusCode.Forbidden;
        // The first project's runs are refused as a whole, which says nothing of the second's.
        test.Services.Settings.Update(s => s with { Access = AccessSettings.Of(s).WithRefused([AccessArea.Runs], test.Time.GetUtcNow()) });
        using var tab = new PipelineRunItemTab(7201, test.Services.Connection.Projects[1], test.Services);
        tab.OnShown();
        await tab.WhenIdleAsync();

        var refusal = refusals.Explain(tab, inBrowser: null);

        await Assert.That(refusal!.Text).IsEqualTo("Run 7201 cannot be shown here: Azure DevOps says you have no access to it.");
        await refusal.OpenCommand.ExecuteAsync(null);
        await Assert.That(test.Launcher.Opened.Single().AbsoluteUri).StartsWith("https://dev.azure.com/fabrikam-sample/Billing%20Engine/");
    }

    // Each place's own way to Run new, on a run or a pipeline that does not deploy.
    private static async Task<(IDisposable Owner, Func<bool> Start)> OpenAsync(string from, ActiveConnection connection, TestServices test)
    {
        switch (from)
        {
            case "tab":
                var tab = new PipelineRunItemTab(9120, connection, test.Services);
                tab.OnShown();
                await tab.WhenIdleAsync();
                return (tab, () => tab.StartAction(PipelineActions.RunNew.Name));
            case "my work":
                var panel = new PipelineRunPanel(connection, test.Services);
                await panel.WhenLoadedAsync();
                panel.Detail.Selected = panel.Running.Concat(panel.Failed).First(r => r.Id == 9120);
                return (panel, () => panel.Detail.StartAction(PipelineActions.RunNew.Name));
            default:
                var page = new PipelinesViewModel(connection, test.Services, new PaneFocus());
                page.OnShown();
                await page.WhenLoadedAsync();
                if (from == "pipelines")
                {
                    page.StartAction(PipelinesViewModel.ViewAction + "pipelines");
                    await page.WhenLoadedAsync();
                }

                page.StartAction(from == "pipelines" ? PipelineListPanel.SelectAction + "52" : "select-run:9120");
                await page.WhenLoadedAsync();
                return (page, () => page.StartAction(from == "pipelines" ? PipelineListActions.RunNew.Name : PipelineActions.RunNew.Name));
        }
    }

    private static async Task<QueuedRunForm> DeploymentsStartAsync(TestServices test, DeploymentsViewModel page, string action)
    {
        await Assert.That(page.StartAction("select-target:orders-api/Test")).IsTrue();
        await Assert.That(page.StartAction(action)).IsTrue();
        await page.WhenLoadedAsync();
        var form = (QueuedRunForm)(await test.Services.Actions.WhenConfirmingAsync()).Form!;
        if (form is DeployForm deploy)
        {
            await Assert.That(deploy.Fill("version:v2.8.0")).IsTrue();
            await deploy.WhenCheckedAsync();
        }

        return form;
    }

    // "added" changes the projects but not this one; the others replace or end its connection.
    private static async Task ChangeAsync(string change, TestServices test, TwoProjects two)
    {
        var service = test.Services.Connection;
        switch (change)
        {
            case "added":
                await Assert.That(service.AddProject(TwoProjects.Saved(two.Second) with { ProjectId = Guid.Parse("5a3c1e00-0000-4000-8000-000000000901") })).IsNotNull();
                break;
            case "token":
                var first = service.Primary!;
                await service.SaveAsync(first.Organization, "another-token", first.Project, first.ProjectId, first.Team, first.TeamId, "Alex Example", DefaultFixtures.Me);
                break;
            case "removed":
                await Assert.That(await service.RemoveProjectAsync(service.Projects[1].Key)).IsNull();
                break;
            default:
                break;
        }
    }

    private static async Task CheckAsync(ActionForm form)
    {
        form.CheckCommand.Execute(null);
        await form.WhenCheckedAsync();
    }

    private static List<(string Method, string Uri, string Body)> Sent(TwoProjects two) =>
        [.. two.Fixtures.Bodies.Where(b => b.Uri.Contains("/_apis/pipelines/", StringComparison.Ordinal))];
}
