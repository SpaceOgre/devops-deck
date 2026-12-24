using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>
/// The title and state of the pull request a run validates: from a list that holds it, else read once for this run in this
/// state. A read that fails (no access) leaves "the pull request this run validates".
/// </summary>
internal sealed class RunPullRequestName
{
    public SelectionLoad Read { get; } = new();

    /// <summary>Names the pull request of <paramref name="row"/>; for none, or a run without one, stops the read under way.</summary>
    public void Show(ActiveConnection connection, PipelineRunRowViewModel? row)
    {
        if (row is not { Snapshot: { PullRequestId: { } id } run })
        {
            Read.Stop();
            return;
        }

        if (PullRequests.PullRequestHeadline.Listed(connection, id) is { } listed)
        {
            Read.Stop();
            row.NamePullRequest(listed.Text);
            return;
        }

        var state = $"{run.State}/{run.Result}";
        if (row.PullRequestReadFor == state)
        {
            return;
        }

        row.PullRequestReadFor = state;
        Read.Start(
            ct => PullRequests.PullRequestHeadline.ReadAsync(connection, id, ct),
            headline => row.NamePullRequest(headline.Text),
            "Could not read the pull request",
            end =>
            {
                if (end == SelectionLoadEnd.Stopped && row.PullRequestReadFor == state)
                {
                    row.PullRequestReadFor = null;
                }
            });
    }
}
