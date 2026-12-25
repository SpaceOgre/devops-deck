using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>One pull request's text from the queue, and what the form makes of it.</summary>
public sealed partial class MergeQueueReading(int pullRequest) : ObservableObject
{
    public int PullRequest { get; } = pullRequest;

    public string Id => $"!{PullRequest.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The queue's text as posted.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = string.Empty;

    /// <summary>What it would say: <c>Place 1, priority, departing</c>.</summary>
    [ObservableProperty]
    public partial string Result { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    internal void Show(MergeQueuePlace place)
    {
        Text = place.Sentence ?? string.Empty;
        Status = MergeQueueState.StatusOf(MergeQueueState.ToneOf(place));
        Result = Describe(place);
    }

    /// <summary>A status in a few words: what it means, its place and priority, and what the queue is doing when the text names it.</summary>
    internal static string Describe(MergeQueuePlace place)
    {
        var activity = place.Activity == place.Sentence ? null : place.Activity;
        return place.Kind switch
        {
            MergeQueueStatusKind.Removed => "Removed from queue",
            MergeQueueStatusKind.NotInQueue => "Not in the queue",
            MergeQueueStatusKind.InQueue or MergeQueueStatusKind.NoStatus or MergeQueueStatusKind.NotRead when place.IsAsWritten => "Not described: shown as posted",
            MergeQueueStatusKind.InQueue or MergeQueueStatusKind.NoStatus or MergeQueueStatusKind.NotRead when place.Place is { } number => string.Join(", ", new[]
            {
                $"Place {number.ToString(CultureInfo.InvariantCulture)}",
                place.IsPriority ? "priority" : null,
                place.IsWaitingItsTurn ? "waiting its turn" : null,
                activity,
            }.OfType<string>()),
            MergeQueueStatusKind.InQueue or MergeQueueStatusKind.NoStatus or MergeQueueStatusKind.NotRead =>
                $"Not ready yet{(place.IsPriority ? ", priority" : string.Empty)}{(activity is null ? string.Empty : $": {activity}")}",
        };
    }
}

/// <summary>
/// "On your pull requests now": the queue's texts on the pull requests already read (<see cref="PostedStatuses"/>, so no
/// request), read with the settings as the form has them by the code that reads them for the Merge queue page
/// (<see cref="MergeQueueStatus"/>). The texts are other people's: plain text, never logged.
/// </summary>
public sealed partial class MergeQueueReadings : ObservableObject
{
    /// <summary>The most pull requests listed; all are counted.</summary>
    public const int MaxShown = 50;

    private const string Follows = "Changes as you type";

    /// <summary>The pull requests with a text from the queue, the newest first.</summary>
    public ObservableCollection<MergeQueueReading> Rows { get; } = [];

    /// <summary>What stands in place of the list, or how many texts no row fits; null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>When the pull requests were last read, and that the box follows the form: <c>Read at 09:41, changes as you type</c>.</summary>
    [ObservableProperty]
    public partial string ReadText { get; private set; } = Follows;

    /// <summary>
    /// Reads every text again. Gives how many pull requests each entry of <c>statuses</c> decides, with one's text; null
    /// while there is nothing to read.
    /// </summary>
    internal IReadOnlyDictionary<int, (int Count, string Example)>? Show(PostedStatuses? posted, MergeQueueSettings? settings)
    {
        if (settings is null)
        {
            Rows.Clear();
            ReadText = Follows;
            Note = "Shown again once the profile can be read.";
            return null;
        }

        var all = posted?.All ?? [];
        var fits = new Dictionary<int, (int Count, string Example)>();
        var (count, undescribed) = (0, 0);
        foreach (var (id, statuses, _) in all)
        {
            if (MergeQueueStatus.Find(statuses, settings, out var entry) is not { Sentence: { } sentence } place)
            {
                continue;
            }

            if (entry is { } index)
            {
                fits[index] = fits.TryGetValue(index, out var before) ? (before.Count + 1, before.Example) : (1, sentence);
            }
            else
            {
                undescribed++;
            }

            if (count < MaxShown)
            {
                RowAt(count, id).Show(place);
            }

            count++;
        }

        while (Rows.Count > Math.Min(count, MaxShown))
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        ReadText = all.Count == 0 ? Follows : $"{ReadAt(all.Min(p => p.SeenAt), all.Max(p => p.SeenAt), posted!.Time)}, changes as you type";
        Note = all.Count == 0 ? "No pull request has been read yet: open the Pull requests page once, then come back."
            : string.IsNullOrWhiteSpace(settings.StatusContext) ? "Choose the check first."
            : count == 0 ? $"None of the {WordText.Count(all.Count, "pull request", "pull requests")} read has this check."
            : Counted(count, undescribed);
        return count == 0 ? null : fits;
    }

    // The day too when it is not today's: the app may have been open since yesterday.
    private static string ReadAt(DateTimeOffset oldest, DateTimeOffset newest, TimeProvider time)
    {
        var today = time.GetLocalNow().Date;
        string At(DateTimeOffset at)
        {
            var local = TimeZoneInfo.ConvertTime(at, time.LocalTimeZone);
            return local.ToString(local.Date == today ? "HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture);
        }

        var (from, to) = (At(oldest), At(newest));
        return from == to ? $"Read at {to}" : $"Read between {from} and {to}";
    }

    private static string? Counted(int count, int undescribed)
    {
        var lines = new[]
        {
            undescribed == 0 ? null : $"No row fits {WordText.Count(undescribed, "text", "texts")}.",
            count <= MaxShown ? null : $"The newest {MaxShown} of {count} pull requests are listed; all are counted.",
        };
        return lines.Any(l => l is not null) ? string.Join(" ", lines.OfType<string>()) : null;
    }

    private MergeQueueReading RowAt(int index, int id)
    {
        if (index < Rows.Count && Rows[index].PullRequest == id)
        {
            return Rows[index];
        }

        var row = new MergeQueueReading(id);
        if (index < Rows.Count)
        {
            Rows[index] = row;
        }
        else
        {
            Rows.Add(row);
        }

        return row;
    }
}
