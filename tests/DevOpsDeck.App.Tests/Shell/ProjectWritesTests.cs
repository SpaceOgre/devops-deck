using DevOpsDeck.App.Features.Sprints;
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
        ("releases", "select-version:v2.9.0|tag-version"),
        ("home", "select-approval|approve-deployment"),
        ("deployments", "select-target:orders-api/Test|redeploy"),
        ("pipelines", "select-run:9120|run-new"),
        ("pipelines", "scope:everyone|select-failed-run|rerun-failed"),
        ("pullrequests", "view:all|select-pull-request:4821|approve"),
        ("pullrequests", "view:all|select-pull-request:4821|new-comment|comment:Checked"),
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
