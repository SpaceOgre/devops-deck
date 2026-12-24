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

    // Settings › Team profile checks and tries every expression again on each key typed in one of them: making them anew each
    // time took over 100 ms with 50 entries. Two profiles' worth and what is being typed.
    private const int MaxKept = 200;

    // Without backtracking the work grows only with the text, so this is not for a bad expression but for a computer that is
    // too busy: time on the clock goes on while the thread waits, and a match given up is a status nobody recognises.
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(1);
    private static readonly Lock _gate = new();
    private static readonly Dictionary<string, Regex> _kept = new(StringComparer.Ordinal);

    /// <summary>What a status can mean.</summary>
    public static IReadOnlyList<string> Meanings { get; } = [Placed, Waiting, Left, Removed];

    public static IReadOnlyList<string> Parts { get; } = [PlacePart, SuffixPart, PriorityPart, ActivityPart];

    /// <summary>The states an entry can ask for.</summary>
    public static IReadOnlyList<string> States { get; } = ["pending", "succeeded", "failed"];

    /// <summary>The expression, or null with <paramref name="error"/> saying why it cannot be used.</summary>
    public static Regex? Read(string pattern, out string? error)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        error = null;
        lock (_gate)
        {
            if (_kept.TryGetValue(pattern, out var kept))
            {
                return kept;
            }
        }

        try
        {
            var expression = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, _limit);
            lock (_gate)
            {
                if (_kept.Count >= MaxKept)
                {
                    _kept.Clear();
                }

                _kept[pattern] = expression;
            }

            return expression;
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
