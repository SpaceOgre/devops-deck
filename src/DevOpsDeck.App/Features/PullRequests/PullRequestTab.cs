namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>The tabs of the pull request pane, in the order of their keys (1 to 4).</summary>
public enum PullRequestTab
{
    /// <summary>Checks, reviewers, linked work items and the description.</summary>
    Overview,

    /// <summary>The comment threads.</summary>
    Comments,

    /// <summary>The files of the latest iteration.</summary>
    Files,

    /// <summary>The commits.</summary>
    Commits,
}

/// <summary>The tabs' names for <c>--action tab:comments</c>, the palette and the keys.</summary>
public static class PullRequestTabs
{
    /// <summary>The prefix of the action that shows a tab: <c>tab:overview</c>, <c>tab:comments</c>, <c>tab:files</c>, <c>tab:commits</c>.</summary>
    public const string ActionPrefix = "tab:";

    public static IReadOnlyList<PullRequestTab> All { get; } = [PullRequestTab.Overview, PullRequestTab.Comments, PullRequestTab.Files, PullRequestTab.Commits];

    /// <summary>The tab's name: <c>comments</c>.</summary>
    public static string Name(PullRequestTab tab) => tab.ToString().ToLowerInvariant();

    /// <summary>The tab's action name: <c>tab:comments</c>.</summary>
    public static string ActionName(PullRequestTab tab) => ActionPrefix + Name(tab);

    /// <summary>The key that shows the tab: <c>1</c> to <c>4</c>.</summary>
    public static string Shortcut(PullRequestTab tab) => ((int)tab + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The Comments tab's count. Once the threads are read: the number of threads shown (<c>Comments 3</c>), and when
    /// some are unresolved that number first, in the waiting tone (<c>Comments 1/3</c>). Before that, the row's
    /// unresolved count stands in, never as a total: <c>2/…</c>, or nothing when it is 0 or unknown.
    /// </summary>
    public static TabCount CommentsCount(IReadOnlyList<PullRequestThread>? threads, int? rowUnresolved)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (threads is null)
        {
            return rowUnresolved is > 0 and var unresolvedBefore
                ? new TabCount("…", unresolvedBefore.ToString(culture),
                    $"{unresolvedBefore.ToString(culture)} unresolved; the total shows once the threads are read")
                : new TabCount(string.Empty, string.Empty, null);
        }

        var total = threads.Count;
        var unresolved = threads.Count(t => t.IsUnresolved);
        var totalText = total.ToString(culture);
        var threadsWord = total == 1 ? "thread" : "threads";
        return total == 0
            ? new TabCount(string.Empty, string.Empty, "No comments")
            : unresolved == 0
                ? new TabCount(totalText, string.Empty, total == 1 ? "1 thread, resolved" : $"{totalText} threads, all resolved")
                : new TabCount(totalText, unresolved.ToString(culture), $"{unresolved.ToString(culture)} unresolved of {totalText} {threadsWord}");
    }

    /// <summary>Reads <c>tab:comments</c> (or <c>tab:2</c>), ignoring case.</summary>
    public static bool TryParseAction(string name, out PullRequestTab tab)
    {
        ArgumentNullException.ThrowIfNull(name);
        tab = PullRequestTab.Overview;
        if (!name.StartsWith(ActionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var value = name[ActionPrefix.Length..].Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(Name(candidate), value, StringComparison.OrdinalIgnoreCase) || value == Shortcut(candidate))
            {
                tab = candidate;
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// What a tab shows after its title: <see cref="Count"/> (muted), led by <see cref="Attention"/> in the waiting tone
/// when that is not empty (<c>1/3</c>), and <see cref="Description"/> in words for the tooltip.
/// </summary>
public sealed record TabCount(string Count, string Attention, string? Description);
