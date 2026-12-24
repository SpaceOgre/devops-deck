using System.Globalization;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>A work item or pull request a mention can name.</summary>
/// <param name="Shown">What it is, as a mention of it is shown.</param>
/// <param name="By">Who opened a pull request, or null.</param>
/// <param name="IsMine">That is the signed-in user.</param>
public sealed record MentionItem(MarkdownMention Shown, string? By = null, bool IsMine = false)
{
    /// <summary>What the row says at its end besides the state: who opened it.</summary>
    public string? Label => IsMine ? "You" : By;
}

/// <summary>What a search for work items gave.</summary>
public union MentionSearch(MentionItemsFound, MentionSearchFailed);

/// <summary>An answer, maybe with none in it.</summary>
/// <param name="Items">The work items.</param>
/// <param name="Note">What to say under them, or instead of them; null when there is nothing to add.</param>
public sealed record MentionItemsFound(IReadOnlyList<MentionItem> Items, string? Note);

/// <summary>There was no answer.</summary>
/// <param name="Why">What to say of it.</param>
public sealed record MentionSearchFailed(string Why);

/// <summary>The work items and pull requests a message suggests.</summary>
public interface IMentionItems
{
    /// <summary>What the app holds already, the nearest first. Asked with every letter: it reads nothing.</summary>
    IReadOnlyList<MentionItem> Held(MentionKind kind);

    /// <summary>Asks Azure DevOps for work items, because the person chose to.</summary>
    Task<MentionSearch> SearchAsync(string words);
}

/// <summary>An item that matches, and the part of its title that does; none when its number or who opened it does.</summary>
public sealed record MentionItemMatch(MentionItem Item, int MatchStart = 0, int MatchLength = 0);

/// <summary>Filtering and order of the suggested work items and pull requests.</summary>
public static class MentionItemFilter
{
    /// <summary>
    /// The items whose number starts with <paramref name="query"/>, or whose title or author has it (case and accents ignored),
    /// each once: that number itself, then numbers, then titles that start with it, then those with a word that does, then the
    /// rest; in the order given within each. A space at the end counts, so a sentence that goes on matches nothing.
    /// </summary>
    public static IReadOnlyList<MentionItemMatch> Filter(IEnumerable<MentionItem> items, string query)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(query);
        var wanted = MentionFilter.Fold(query).Text;
        return [.. items
            .DistinctBy(i => (i.Shown.Kind, i.Shown.Id))
            .Select(i => Match(i, wanted))
            .Where(m => m.Rank >= 0)
            .OrderBy(m => m.Rank)
            .Select(m => m.Match)];
    }

    private static (MentionItemMatch Match, int Rank) Match(MentionItem item, string wanted)
    {
        var id = item.Shown.Id.ToString(CultureInfo.InvariantCulture);
        if (wanted.Length == 0 || id.StartsWith(wanted, StringComparison.Ordinal))
        {
            return (new MentionItemMatch(item), id == wanted ? 0 : 1);
        }

        var (title, map) = MentionFilter.Fold(item.Shown.Title);
        var inside = -1;
        for (var at = title.IndexOf(wanted, StringComparison.Ordinal); at >= 0; at = title.IndexOf(wanted, at + 1, StringComparison.Ordinal))
        {
            if (at == 0 || !char.IsLetterOrDigit(title[at - 1]))
            {
                return (Marked(at), at == 0 ? 2 : 3);
            }

            inside = inside < 0 ? at : inside;
        }

        return inside >= 0 ? (Marked(inside), 4)
            : item.By is { } by && MentionFilter.Fold(by).Text.Contains(wanted, StringComparison.Ordinal) ? (new MentionItemMatch(item), 5)
            : (new MentionItemMatch(item), -1);

        MentionItemMatch Marked(int at) => new(item, map[at], map[at + wanted.Length - 1] + 1 - map[at]);
    }
}
