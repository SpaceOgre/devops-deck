using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// A regular expression of the profile's <c>mergeQueue</c> section, and the words that section may use. It comes from a file
/// and runs on the UI thread for every pull request, so it is matched in linear time (no backtracking) and with a time
/// limit; one that runs out counts as no match.
/// </summary>
public static class MergeQueueExpression
{
    public const string Placed = "placed";
    public const string Waiting = "waiting";
    public const string Left = "left";
    public const string Removed = "removed";

    /// <summary>The named parts an entry's text may have.</summary>
    public const string PlacePart = "place";
    public const string SuffixPart = "suffix";
    public const string PriorityPart = "priority";
    public const string ActivityPart = "activity";

    /// <summary>The most entries <c>statuses</c> may have, and the most characters an expression: both are read for every pull request.</summary>
    public const int MaxEntries = 50;
    public const int MaxLength = 1000;

    private static readonly TimeSpan _limit = TimeSpan.FromMilliseconds(50);

    /// <summary>What a status can mean.</summary>
    public static IReadOnlyList<string> Meanings { get; } = [Placed, Waiting, Left, Removed];

    public static IReadOnlyList<string> Parts { get; } = [PlacePart, SuffixPart, PriorityPart, ActivityPart];

    /// <summary>The states an entry can ask for.</summary>
    public static IReadOnlyList<string> States { get; } = ["pending", "succeeded", "failed"];

    /// <summary>The expression, or null with <paramref name="error"/> saying why it cannot be used.</summary>
    public static Regex? Read(string pattern, out string? error)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        try
        {
            error = null;
            return new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, _limit);
        }
        catch (RegexParseException ex)
        {
            error = $"it cannot be read at character {ex.Offset + 1} ({ex.Error})";
        }
        catch (NotSupportedException)
        {
            error = "it looks ahead or behind, or refers back to an earlier part, which is not supported";
        }

        return null;
    }

    /// <summary>The match, or null when it does not match or the time ran out.</summary>
    public static Match? Match(Regex expression, string text)
    {
        ArgumentNullException.ThrowIfNull(expression);
        try
        {
            return expression.Match(text) is { Success: true } match ? match : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }
}
