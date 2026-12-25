using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>The wiki texts that could not be written to the disk, for the question before the app closes: they are lost with it.</summary>
/// <param name="connections">The texts of every connection that has some.</param>
public sealed class UnwrittenWikiTexts(Func<IReadOnlyList<ConnectionWikiDrafts>> connections) : IUnsentDraft
{
    // Asked about, and the app was to close without them: a text typed after that is another.
    private readonly HashSet<WikiDraft> _letGo = new(ReferenceEqualityComparer.Instance);

    /// <summary>Writes them once more, before anything is asked about them. It waits for the disk.</summary>
    public void TryAgain()
    {
        foreach (var drafts in connections())
        {
            drafts.TryAllAgain();
        }
    }

    public string? Unsent => Titles is { Count: > 0 } titles
        ? $"your text of {WordText.Join(titles)} cannot be written to this computer's disk now, so it is only in this window"
        : null;

    public string Noun => "wiki text";

    public string? PageKey => null;

    public string? ShowAction => null;

    public bool BelongsTo(Uri organization, Guid projectId, Guid teamId) => true;

    /// <summary>The app may close without them. They stay as long as it runs.</summary>
    public void Discard() => _letGo.UnionWith(Texts);

    public string? PlannedFor(ActiveConnection project, int workItemId) => null;

    public void Remove(ActiveConnection project, int workItemId)
    {
    }

    private IEnumerable<WikiDraft> Texts => connections().SelectMany(c => c.Unwritten);

    private List<string> Titles => [.. Texts.Where(t => !_letGo.Contains(t)).Select(t => t.Page.Path[(t.Page.Path.LastIndexOf('/') + 1)..])];
}
