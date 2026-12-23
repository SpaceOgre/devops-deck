using DevOpsDeck.App.Shared.Drafts;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>Keeps the pencil and its number right on the rows a list shows, on every page that has the pull request row.</summary>
public sealed class DraftMarks : IDisposable
{
    private readonly ConnectionDrafts _drafts;
    private IReadOnlyList<PullRequestRowViewModel> _rows = [];

    public DraftMarks(ConnectionDrafts drafts)
    {
        _drafts = drafts;
        _drafts.Changed += OnChanged;
    }

    /// <summary>These rows show from now on.</summary>
    public void Mark(IEnumerable<PullRequestRowViewModel> rows)
    {
        _rows = [.. rows];
        Mark();
    }

    public void Dispose() => _drafts.Changed -= OnChanged;

    private void OnChanged(object? sender, EventArgs e) => Mark();

    private void Mark()
    {
        var counts = _drafts.All.CountBy(d => (d.RepositoryId, d.PullRequestId)).ToDictionary(p => p.Key, p => p.Value);
        foreach (var row in _rows)
        {
            row.DraftCount = row.Snapshot is { } pr ? counts.GetValueOrDefault((pr.RepositoryId, pr.Id)) : 0;
        }
    }
}
