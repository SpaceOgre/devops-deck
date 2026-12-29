using System.Globalization;
using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// Copy id (Ctrl+C with no text selected) and Copy link (Ctrl+Shift+C) on a pipeline run, and on a deploy approval (its
/// run's). The id is the run's build id (<c>9117</c>, the <c>buildId</c> of its address and what the REST API and the
/// <c>#9117</c> in the detail pane name), not its run number (<c>20261214.3</c>), which is not unique across pipelines and
/// stays selectable in the header. An approval's own id is a GUID nobody writes, so an approval copies its run's id and
/// link. Nothing is sent to Azure DevOps.
/// </summary>
public static class CopyPipelineRun
{
    public static ActionRequest Id(PipelineRunSnapshot run, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(clipboard);
        var id = CopiedId.Of(run.Id);
        return ActionRequest.Copy($"the id of {run.Name}", id, $"Copied {id}", clipboard.SetTextAsync);
    }

    public static ActionRequest Link(ActiveConnection connection, PipelineRunSnapshot run, ITextClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(clipboard);
        return ActionRequest.Copy($"the link to {run.Name}", PipelineRunAddress.Url(connection, run).AbsoluteUri, $"Copied the link to {run.Name}", clipboard.SetTextAsync);
    }
}
