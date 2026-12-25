using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Features.Wiki;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// What is started on a page of one project is sent in that project, though another one is shown by the time it is
/// confirmed. Both projects have the same numbers, so only the address tells a right write from a wrong one.
/// </summary>
[TestExecutor<DedicatedThreadExecutor>]
public class ProjectWritesTests
{
    public static IEnumerable<(string Page, string Actions)> Dialogs() =>
    [
        ("sprints", "scope:everyone|select-work-item:4101|new-comment|comment:Checked"),
        ("sprints", "scope:everyone|select-work-item:4101|edit|title:Another title|review"),
        ("sprints", "view:backlog|new-story|title:A new story|review"),
        ("sprints", "view:plan|select-work-item|plan-move|plan-review"),
        ("pipelines", "view:library|select-group:21|edit|set:Api.TimeoutSeconds=31|review"),
        ("wiki", "edit-page:Sample-Project.wiki//%2FWelcome|write:Another text|save-wiki-page"),
        ("releases", "select-version:v2.9.0|tag-version"),
        ("home", "select-approval|approve-deployment"),
        ("deployments", "select-target:orders-api/Test|redeploy"),
        ("pipelines", "select-run:9120|run-new"),
        ("pipelines", "scope:everyone|select-failed-run|rerun-failed"),
        ("pullrequests", "view:all|select-pull-request:4821|approve"),
        ("pullrequests", "view:all|select-pull-request:4821|new-comment|comment:Checked"),
        ("pullrequests", "view:all|select-pull-request:4821|tab:comments|edit-comment:9:2|comment:Checked"),
        ("pullrequests", "view:all|select-pull-request:4821|edit-description|comment:Another text"),
        ("sprints", "scope:everyone|select-work-item:4101|edit-comment:205|comment:Checked"),
    ];

    [Test]
    [MethodDataSource(nameof(Dialogs))]
    public async Task A_dialog_sends_to_its_own_project_while_another_is_shown(string page, string actions)
    {
        await Assert.That(await SentElsewhereAsync(page, actions.Split('|'), of: 2, shown: 1)).IsEmpty();
        await Assert.That(await SentElsewhereAsync(page, actions.Split('|'), of: 1, shown: 2)).IsEmpty();
    }

    public static IEnumerable<(string Page, string Actions)> Direct() =>
    [
        ("sprints", "view:backlog|select-work-item:4113|next-state"),
        ("mergequeue", "make-priority"),
        ("pullrequests", "view:all|select-pull-request:4821|tab:comments|resolve-thread"),
    ];

    [Test]
    [MethodDataSource(nameof(Direct))]
    public async Task A_direct_action_and_its_Undo_go_to_its_own_project_though_another_is_shown_meanwhile(string page, string actions)
    {
        foreach (var of in new[] { 2, 1 })
        {
            using var app = new CopiedProjects();
            app.Shell.Start();
            await app.OpenAsync(page, of);
            var steps = actions.Split('|');
            foreach (var action in steps[..^1])
            {
                await Wait.UntilAsync(() => app.Shell.StartAction(action), action, limit: TimeSpan.FromSeconds(15));
                await app.SettleAsync();
            }

            // What it asks for first is answered only once the other project is shown.
            var release = new TaskCompletionSource();
            app.Hold = (project, _) => project == of ? release.Task : null;
            await Assert.That(app.Shell.StartAction(steps[^1])).IsTrue();
            app.Shell.NavigateTo(page, app.Projects[2 - of]);
            await Assert.That(app.Marked).IsEqualTo(app.Projects[2 - of].Project);
            release.SetResult();
            app.Hold = null;
            await app.SettleAsync();
            await app.Test.Services.Actions.LastRun.WaitAsync(TimeSpan.FromSeconds(20));
            await Assert.That(app.Writes.Count).IsGreaterThan(0);
            var sent = app.Writes.Count;

            app.Test.Services.Actions.RunUndo(app.Test.Services.Actions.PendingUndo!);
            await app.SettleAsync();
            await app.Test.Services.Actions.LastRun.WaitAsync(TimeSpan.FromSeconds(20));
            await Assert.That(app.Writes.Count).IsGreaterThan(sent);
            await Assert.That(Elsewhere(app, of)).IsEmpty();
        }
    }

    [Test]
    public async Task A_wiki_text_is_kept_for_its_own_project_though_the_other_has_the_same_page()
    {
        using var app = new CopiedProjects();
        app.Shell.Start();
        await app.OpenAsync("wiki", 2);
        foreach (var action in new[] { "edit-page:Sample-Project.wiki//%2FWelcome", "write:Only of the second" })
        {
            await Wait.UntilAsync(() => app.Shell.StartAction(action), action, limit: TimeSpan.FromSeconds(15));
            await app.SettleAsync();
        }

        // Written, the page takes the whole width: no row, and another project's page is as it was.
        await Assert.That(app.Page.ProjectChoices).IsEqualTo(0);
        await app.OpenAsync("wiki");
        await Assert.That(app.Marked).IsEqualTo("Sample Project");
        await Assert.That(((WikiViewModel)app.Page).Board.Editing.IsOpen).IsFalse();
        await Assert.That(((WikiViewModel)app.Page).Board.NotSaved).IsEmpty();
        var kept = app.Test.Services.WikiDrafts.For(app.Projects[1].CacheKey).All.Single();
        await Assert.That(kept.Text).Contains("Only of the second");
        await Assert.That(kept.Page.ProjectId).IsEqualTo(app.Projects[1].ProjectId);

        await app.OpenAsync("wiki", 2);
        await Assert.That(((WikiViewModel)app.Page).Board.Editing.IsOpen).IsTrue();
    }

    [Test]
    public async Task An_edited_description_is_kept_and_saved_for_its_own_project_though_the_other_has_the_same_number()
    {
        using var app = new CopiedProjects();
        app.Shell.Start();
        var pipeline = app.Test.Services.Actions;
        var saved = new List<(int Project, int Id)>();
        SavedDescriptions.For(app.Projects[0]).Saved += id => saved.Add((1, id));
        SavedDescriptions.For(app.Projects[1]).Saved += id => saved.Add((2, id));
        var there = await EditAsync(1);
        pipeline.Cancel();
        await EditAsync(2);
        pipeline.Comment = "Only of the second";
        pipeline.Cancel();
        await pipeline.LastRun;

        // What was typed and not saved is the second's alone.
        await Assert.That(await EditAsync(1)).IsEqualTo(there);
        pipeline.Cancel();
        await Assert.That(await EditAsync(2)).IsEqualTo("Only of the second");
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent);
        await app.SettleAsync();

        // So is what was saved, which every row of that pull request is told.
        await Assert.That(saved).IsEquivalentTo([(2, 4821)]);
        await Assert.That(Elsewhere(app, of: 2)).IsEmpty();

        async Task<string> EditAsync(int of)
        {
            await app.OpenAsync("pullrequests", of);
            foreach (var action in new[] { "view:all", "select-pull-request:4821", "edit-description" })
            {
                await Wait.UntilAsync(() => app.Shell.StartAction(action), action, limit: TimeSpan.FromSeconds(15));
                await app.SettleAsync();
            }

            await pipeline.WhenConfirmingAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await Assert.That(pipeline.Pending!.ShownProject).IsEqualTo($"Project: {app.Projects[of - 1].Project}");
            return pipeline.Comment;
        }
    }

    [Test]
    public async Task A_write_that_names_no_project_is_refused_while_several_are_connected()
    {
        foreach (var (count, outcome) in new[] { (2, ActionOutcome.NotSent), (1, ActionOutcome.Sent) })
        {
            using var app = new CopiedProjects(count);
            var pipeline = app.Test.Services.Actions;
            var sent = 0;
            var write = new WriteRequest("PATCH", new Uri("https://dev.azure.com/fabrikam-sample/_apis/wit/workitems/4101"), "[]");
            var name = DirectActions.Names.First();
            ActionRequest Direct() => ActionRequest.ForDirectWrite(name, "Done", write, "#4101", _ => { sent++; return Task.CompletedTask; }, Direct);

            await Assert.That(await pipeline.RunAsync(Direct())).IsEqualTo(outcome);
            await Assert.That(sent).IsEqualTo(count == 1 ? 1 : 0);
            await Assert.That(pipeline.LastResult!.Message).IsEqualTo(count == 1 ? "Done" : WriteWithoutProject.Message);
            await Assert.That(ActionRequest.ForWrite("Do?", "It is done.", write, "#4101", "Do", _ => Task.CompletedTask).IsWrite).IsTrue();
            await Assert.That(ActionRequest.ForQuestion("Go on?", "Nothing is sent.", "#4101", "Go on").IsWrite).IsFalse();

            // Its own project's goes.
            await Assert.That(await pipeline.RunAsync(Direct().On(app.Projects[^1]))).IsEqualTo(ActionOutcome.Sent);
        }
    }

    // A work item is changed by its number alone, which is unique in an organisation: such a write names no project.
    private static IEnumerable<string> Elsewhere(CopiedProjects app, int of) =>
        app.Writes.Where(w => w.Project != of && w.Project != 0).Select(w => $"{w.Method} {w.Uri}").Distinct();

    // What was sent to another project than the dialog's.
    private static async Task<IReadOnlyList<string>> SentElsewhereAsync(string page, string[] actions, int of, int shown)
    {
        using var app = new CopiedProjects();
        app.Shell.Start();
        await app.OpenAsync(page, of);
        foreach (var action in actions)
        {
            // One in a dialog waits for what the dialog reads first.
            await Wait.UntilAsync(() => app.Shell.StartAction(action), action, limit: TimeSpan.FromSeconds(15));
            await app.SettleAsync();
        }

        var pipeline = app.Test.Services.Actions;
        var pending = await pipeline.WhenConfirmingAsync().WaitAsync(TimeSpan.FromSeconds(20));
        await Assert.That(pending.ShownProject).IsEqualTo($"Project: {app.Projects[of - 1].Project}");
        // Not OpenAsync: a work item of the dialog's project keeps answering as one of it.
        app.Shell.NavigateTo(page, app.Projects[shown - 1]);
        await app.SettleAsync();
        await Assert.That(page == "home" ? app.Projects[shown - 1].Project : app.Marked).IsEqualTo(app.Projects[shown - 1].Project);
        if (pending.Form is { } form)
        {
            form.CheckCommand.Execute(null);
            await form.WhenCheckedAsync();
        }

        await Assert.That(pipeline.CanConfirm).IsTrue().Because(pending.Form?.Problem ?? string.Empty);
        pipeline.Confirm();
        await Assert.That(await pipeline.LastRun).IsEqualTo(ActionOutcome.Sent).Because(pipeline.LastResult?.Message ?? string.Empty);
        await app.SettleAsync();
        await Assert.That(app.Writes.Count).IsGreaterThan(0);
        return [.. Elsewhere(app, of)];
    }
}
