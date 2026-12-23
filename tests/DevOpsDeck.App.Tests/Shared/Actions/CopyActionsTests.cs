using Avalonia.Input;
using DevOpsDeck.App.Features.Pipelines;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Actions;

/// <summary>Copy id and Copy link: the keys, the right-click menu and what each kind of row puts on the clipboard.</summary>
public class CopyActionsTests
{
    [Test]
    [Arguments(Key.C, KeyModifiers.Control, CopyActions.IdName)]
    [Arguments(Key.C, KeyModifiers.Control | KeyModifiers.Shift, CopyActions.LinkName)]
    [Arguments(Key.C, KeyModifiers.None, null)]
    [Arguments(Key.V, KeyModifiers.Control, null)]
    public async Task Ctrl_C_copies_the_id_and_Ctrl_Shift_C_the_link(Key key, KeyModifiers modifiers, string? expected)
    {
        await Assert.That(ListKeyboard.CopyFor(key, modifiers)).IsEqualTo(expected);
        await Assert.That(ListKeyboard.MoveFor(key, modifiers)).IsEqualTo(0);
    }

    [Test]
    public async Task The_row_menu_offers_copy_id_copy_link_and_open_in_browser()
    {
        await Assert.That(RowContextMenu.Entries.Select(e => e.Action)).IsEquivalentTo(
            [CopyActions.IdName, CopyActions.LinkName, "open"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_work_item_copies_its_number_and_a_run_its_build_id_without_a_dialog()
    {
        using var fixtures = new DefaultFixtures();
        var clipboard = new RecordingClipboard();
        var pipeline = new ActionPipeline();
        var item = (await LoadWorkItems.RunAsync(
            fixtures.Connection,
            new WorkItemStatesCache(fixtures.Connection, fixtures.Snapshots, fixtures.Time),
            fixtures.Time,
            CancellationToken.None)).Items.Single(i => i.Id == 4102);
        var run = (await LoadPipelineRuns.RunAsync(fixtures.Connection, null, fixtures.Time, CancellationToken.None)).Runs.Single(r => r.Id == 9117);

        await Assert.That(await pipeline.RunAsync(CopyWorkItem.Id(item, clipboard))).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(pipeline.LastResult!.Message).IsEqualTo("Copied 4102");
        await Assert.That(await pipeline.RunAsync(CopyWorkItem.Link(fixtures.Connection, item, clipboard))).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(await pipeline.RunAsync(CopyPipelineRun.Id(run, clipboard))).IsEqualTo(ActionOutcome.Sent);
        await Assert.That(await pipeline.RunAsync(CopyPipelineRun.Link(fixtures.Connection, run, clipboard))).IsEqualTo(ActionOutcome.Sent);

        await Assert.That(clipboard.Copied).IsEquivalentTo(
        [
            "4102",
            "https://dev.azure.com/fabrikam-sample/Sample%20Project/_workitems/edit/4102",
            "9117",
            OpenPipelineRunInBrowser.Url(fixtures.Connection, run).AbsoluteUri,
        ], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_clipboard_that_cannot_be_written_is_reported_as_a_failure()
    {
        var pipeline = new ActionPipeline();

        var outcome = await pipeline.RunAsync(ActionRequest.Copy("the id", "4102", "Copied 4102", _ => Task.FromResult(false)));

        await Assert.That(outcome).IsEqualTo(ActionOutcome.Failed);
        await Assert.That(pipeline.LastResult!.Message).Contains("clipboard");
    }
}
