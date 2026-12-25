using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// The words for what would be lost when the app closes, the project changes or the app disconnects: one plan, edits of work
/// items, or both. Everything unsent is named, whichever slice keeps it.
/// </summary>
/// <param name="All">The drafts that hold something unsent.</param>
public sealed record UnsentDrafts(IReadOnlyList<IUnsentDraft> All)
{
    /// <summary>The ones of <paramref name="drafts"/> that hold something now.</summary>
    public static UnsentDrafts Of(IEnumerable<IUnsentDraft> drafts) => new([.. drafts.Where(d => d.Unsent is not null)]);

    public bool Any => All.Count > 0;

    // "plan" is one; "work item edits", or two kinds together, are many.
    private bool IsOne => All is [{ Noun: var noun }] && !noun.EndsWith('s');

    /// <summary><c>plan</c>, <c>plan and work item edits</c>, <c>plans</c> for those of two projects.</summary>
    public string Noun => WordText.Join([.. All.GroupBy(d => d.Noun).Select(n => n.Count() > 1 && !n.Key.EndsWith('s') ? $"{n.Key}s" : n.Key)]);

    /// <summary><c>is</c> or <c>are</c>.</summary>
    public string Is => IsOne ? "is" : "are";

    public string Was => IsOne ? "was" : "were";

    /// <summary><c>it</c> or <c>them</c>.</summary>
    public string It => IsOne ? "it" : "them";

    /// <summary>A verb's ending with it: <c>belongs</c>, <c>belong</c>.</summary>
    public string S => IsOne ? "s" : string.Empty;

    /// <summary>What is not sent, in words: <c>4 stories moved, nothing sent yet</c>.</summary>
    public string Unsent => string.Join("; ", All.Select(d => d.Unsent));

    public string KeepText => $"Keep the {Noun}";

    public void Discard()
    {
        foreach (var draft in All)
        {
            draft.Discard();
        }
    }
}
