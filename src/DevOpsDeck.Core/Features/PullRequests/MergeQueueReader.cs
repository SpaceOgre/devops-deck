using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>
/// Reads a merge queue's statuses with the entries of the profile's <c>mergeQueue.statuses</c>, in their order: the first
/// that fits says what the status means. Made once per settings object. An entry that cannot be used (the profile's
/// validation says which) is left out, so its statuses are shown as posted.
/// </summary>
internal sealed class MergeQueueReader
{
    private static readonly ConditionalWeakTable<MergeQueueSettings, MergeQueueReader> _readers = [];

    private readonly List<(int Index, string Means, Regex? Text, string? State)> _entries = [];
    private readonly Regex? _waitingActivity;

    private MergeQueueReader(MergeQueueSettings settings)
    {
        for (var i = 0; i < (settings.Statuses?.Count ?? 0); i++)
        {
            if (settings.Statuses![i] is not { } entry)
            {
                continue;
            }

            var means = MergeQueueExpression.Meanings.FirstOrDefault(m => string.Equals(m, entry.Means?.Trim(), StringComparison.OrdinalIgnoreCase));
            var text = string.IsNullOrWhiteSpace(entry.Text) ? null : MergeQueueExpression.Read(entry.Text, out _);
            var isUnreadable = text is null && !string.IsNullOrWhiteSpace(entry.Text);
            var isEmpty = text is null && string.IsNullOrWhiteSpace(entry.State);
            if (means is not null && !isUnreadable && !isEmpty)
            {
                _entries.Add((i, means, text, string.IsNullOrWhiteSpace(entry.State) ? null : entry.State.Trim()));
            }
        }

        _waitingActivity = string.IsNullOrWhiteSpace(settings.WaitingActivity) ? null : MergeQueueExpression.Read(settings.WaitingActivity, out _);
    }

    public static MergeQueueReader For(MergeQueueSettings settings) => _readers.GetValue(settings, s => new MergeQueueReader(s));

    /// <summary>
    /// What the status says, with its text (or its state in words when it has none) as the sentence shown, and the place in
    /// <c>statuses</c> of the entry that says so (null: none fits).
    /// </summary>
    public (MergeQueuePlace Place, int? Entry) Read(GitStatusState state, string? description)
    {
        var text = description?.Trim() ?? string.Empty;
        var sentence = text.Length == 0 ? MergeQueueStatus.DescribeState(state) : text;
        foreach (var (index, means, expression, wanted) in _entries)
        {
            if (wanted is not null && !HasState(state, wanted))
            {
                continue;
            }

            var match = expression is null ? null : MergeQueueExpression.Match(expression, text);
            if (expression is not null && match is null)
            {
                continue;
            }

            var place = means == MergeQueueExpression.Placed ? PlaceOf(match) : null;
            if (means == MergeQueueExpression.Placed && place is null)
            {
                continue;
            }

            return (Of(means, place, match, sentence), index);
        }

        return (new MergeQueuePlace(null, sentence, false, IsAsWritten: true) { Sentence = sentence }, null);
    }

    private MergeQueuePlace Of(string means, int? place, Match? match, string sentence)
    {
        var activity = Part(match, MergeQueueExpression.ActivityPart)?.Trim() is { Length: > 0 } said ? said : sentence;
        var isPriority = Part(match, MergeQueueExpression.PriorityPart) is not null;
        return means switch
        {
            MergeQueueExpression.Placed => new(place, activity, isPriority)
            {
                Sentence = sentence,
                IsWaitingItsTurn = _waitingActivity is not null && MergeQueueExpression.Match(_waitingActivity, activity) is not null,
            },
            MergeQueueExpression.Waiting => new(null, activity, isPriority) { Sentence = sentence },
            MergeQueueExpression.Left => new(null, sentence, false, IsAsWritten: true) { Sentence = sentence, Kind = MergeQueueStatusKind.NotInQueue },
            _ => new(null, sentence, false, IsAsWritten: true) { Sentence = sentence, Kind = MergeQueueStatusKind.Removed },
        };
    }

    // The place in line (1 or more). An ordinal's suffix, when the expression names it, must be the number's own.
    private static int? PlaceOf(Match? match) =>
        Part(match, MergeQueueExpression.PlacePart) is { } digits
        && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var place)
        && place > 0
        && (Part(match, MergeQueueExpression.SuffixPart) is not { } suffix || MergeQueueStatus.Ordinal(place) == digits + suffix)
            ? place
            : null;

    private static string? Part(Match? match, string name) => match?.Groups[name] is { Success: true } part ? part.Value : null;

    private static bool HasState(GitStatusState state, string wanted) =>
        string.Equals(state == GitStatusState.Error ? "failed" : state.ToString(), wanted, StringComparison.OrdinalIgnoreCase);
}
