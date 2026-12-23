namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// The find box's and the matching word's actions, the same in a pull request's diff and a commit's: Ctrl+F, F3,
/// Shift+F3, Ctrl+Shift+Down / Up, and <c>find:</c>, <c>find-case:</c> and <c>word:</c> for <c>--action</c>.
/// </summary>
internal static class DiffFindActions
{
    /// <summary>Whether <paramref name="name"/> is one of them.</summary>
    public static bool Handles(string name) =>
        PullRequestActions.FindInFile.Is(name) || PullRequestActions.FindNext.Is(name) || PullRequestActions.FindPrevious.Is(name)
        || PullRequestActions.NextWord.Is(name) || PullRequestActions.PreviousWord.Is(name)
        || name.StartsWith(PullRequestActions.FindPrefix, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(PullRequestActions.FindCasePrefix, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(PullRequestActions.WordPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Does it on the diff shown; false when it did nothing (no place, an unknown value, a diff loading or failed).</summary>
    public static bool Start(FileDiffViewModel diff, string name)
    {
        ArgumentNullException.ThrowIfNull(diff);
        if (!diff.IsShown)
        {
            // Nothing to find in yet (or ever): Ctrl+F goes to the list's filter instead.
            return false;
        }
        if (PullRequestActions.FindInFile.Is(name))
        {
            diff.Find.OpenFind();
            return true;
        }

        if (PullRequestActions.FindNext.Is(name) || PullRequestActions.FindPrevious.Is(name))
        {
            return diff.Find.MoveFind(PullRequestActions.FindNext.Is(name) ? 1 : -1);
        }

        if (PullRequestActions.NextWord.Is(name) || PullRequestActions.PreviousWord.Is(name))
        {
            return diff.Find.MoveWord(PullRequestActions.NextWord.Is(name) ? 1 : -1);
        }

        if (name.StartsWith(PullRequestActions.FindCasePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var value = name[PullRequestActions.FindCasePrefix.Length..].ToLowerInvariant();
            if (value is not ("on" or "off"))
            {
                return false;
            }

            diff.Find.FindMatchCase = value == "on";
            return true;
        }

        if (name.StartsWith(PullRequestActions.FindPrefix, StringComparison.OrdinalIgnoreCase))
        {
            diff.Find.OpenFind();
            diff.Find.FindText = name[PullRequestActions.FindPrefix.Length..];
            return true;
        }

        var word = name[PullRequestActions.WordPrefix.Length..];
        diff.Find.PickWord(word.Length == 0 ? null : word);
        return word.Length == 0 || diff.Find.MatchWord is not null;
    }
}
