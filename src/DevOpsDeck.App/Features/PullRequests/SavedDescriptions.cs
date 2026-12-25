using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>A description Azure DevOps took from this app.</summary>
/// <param name="Text">The whole text.</param>
/// <param name="At">When, among the reads (<see cref="ReadMarks.Take"/>).</param>
internal sealed record SavedDescription(string Text, long At);

/// <summary>
/// The descriptions saved here, by pull request. The same pull request has a row in each list and one in its tab, and a list shows
/// only the first 400 characters: so each pane asks here for the row it shows. One per connection, in memory; only the UI
/// thread uses it.
/// </summary>
internal sealed class SavedDescriptions
{
    private readonly Dictionary<int, SavedDescription> _saved = [];

    public static SavedDescriptions For(ActiveConnection connection) => connection.Memory.Get(() => new SavedDescriptions());

    /// <summary>The description of a pull request, by its id, was saved.</summary>
    public event Action<int>? Saved;

    public void Add(int id, string text)
    {
        _saved[id] = new(text, ReadMarks.Take());
        Saved?.Invoke(id);
    }

    /// <summary>Tells <paramref name="row"/> what was saved of its pull request, if anything.</summary>
    public void Tell(PullRequestRowViewModel? row)
    {
        if (row is not null && _saved.TryGetValue(row.Id, out var saved))
        {
            row.Hear(saved);
        }
    }
}
