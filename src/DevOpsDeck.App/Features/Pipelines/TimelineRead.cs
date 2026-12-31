using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>One read of a run's timeline under way, and who waits for how it ends.</summary>
internal sealed class TimelineRead(int runId)
{
    public int RunId { get; } = runId;

    public Action<SelectionLoadEnd>? Ended { get; set; }
}
