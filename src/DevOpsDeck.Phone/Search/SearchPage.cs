using System.Globalization;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Sprints;

namespace DevOpsDeck.Phone.Search;

/// <summary>Something a search found: a pull request or a work item, whichever is not null.</summary>
public sealed record SearchHit(PullRequestRow? PullRequest, WorkItemRow? WorkItem)
{
    public Screen Opens => PullRequest is { } pr ? new PullRequestScreen(pr.Id) : new WorkItemScreen(WorkItem!.Id);
}

/// <summary>A number or a pasted link that goes straight to its item.</summary>
/// <param name="Words"><c>Open work item 4120</c>.</param>
/// <param name="Opens">Its screen.</param>
public sealed record Straight(string Words, Screen Opens);

/// <summary>What Azure DevOps found.</summary>
/// <param name="Rows">The work items, in its order.</param>
/// <param name="Words">What to say under them, or instead of them; null when there is nothing to add.</param>
/// <param name="HasMore">A second request brings more.</param>
public sealed record FoundInAzureDevOps(IReadOnlyList<WorkItemRow> Rows, string? Words, bool HasMore);

/// <summary>
/// The search. While the person types, only what the app holds in memory is looked through; Azure DevOps is asked by
/// <see cref="AskAsync"/> alone, one request each time. The text is in this object and in that request, and nowhere else:
/// it is not stored, not logged, and not on the back stack.
/// </summary>
public sealed class SearchPage
{
    /// <summary>How many results the first request brings, and how many the one after it.</summary>
    public const int First = 10;

    /// <inheritdoc cref="First"/>
    public const int More = 50;

    /// <summary>How many hits on the phone are shown.</summary>
    public const int MaxHeld = 20;

    private readonly ActiveConnection _connection;
    private readonly PhoneLists _lists;
    private readonly SprintsPage _sprints;
    private readonly Func<Uri, Screen?> _screenFor;
    private readonly TimeProvider _time;
    private bool _isClosed;

    internal SearchPage(ActiveConnection connection, PhoneLists lists, SprintsPage sprints, Func<Uri, Screen?> screenFor, TimeProvider time)
    {
        _connection = connection;
        _lists = lists;
        _sprints = sprints;
        _screenFor = screenFor;
        _time = time;
        Found = new(ReadSubject.Search, time);
        Found.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    public string Text { get; private set; } = string.Empty;

    /// <summary>What Azure DevOps answered for <see cref="Text"/>; nothing until it is asked.</summary>
    public Load<FoundInAzureDevOps> Found { get; }

    /// <summary>What the app holds that matches, exact numbers first.</summary>
    public IReadOnlyList<SearchHit> OnThisPhone { get; private set; } = [];

    /// <summary>The items a number or link names that the app does not hold.</summary>
    public IReadOnlyList<Straight> Straight { get; private set; } = [];

    /// <summary>Whether there is something to ask Azure DevOps for.</summary>
    public bool CanAsk => SearchText.Searched(Text).Length > 0 && !IsAddress;

    private bool IsAddress => Uri.TryCreate(Text.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";

    /// <summary>The person typed: no request, and what was found for another text is gone.</summary>
    public void Type(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_isClosed || text == Text)
        {
            return;
        }

        Text = text;
        LookHere();
        Found.Clear();
    }

    /// <summary>Enter: where a number or link goes, else null, and then Azure DevOps is to be asked.</summary>
    public Screen? Enter()
    {
        var straight = Exact();
        return straight.Count == 0 ? null
            : OnThisPhone.Select(h => h.Opens).FirstOrDefault(straight.Contains) ?? straight[0];
    }

    /// <summary>Asks Azure DevOps, because the person asked for it.</summary>
    public Task AskAsync() => RunAsync(First);

    /// <summary>Asks once more, for more of them.</summary>
    public Task AskMoreAsync() => RunAsync(More);

    internal void Close()
    {
        _isClosed = true;
        Text = string.Empty;
        Found.Stop();
        (OnThisPhone, Straight) = ([], []);
    }

    private async Task RunAsync(int top)
    {
        // Told to wait: the time is on the screen, and asking before it is over only makes it longer.
        if (_isClosed || !CanAsk || Found.IsReading || Found.Trouble?.StopsReading(_time) == true)
        {
            return;
        }

        var text = SearchText.Searched(Text);
        await Found.RunAsync(async ct =>
        {
            var found = await SearchWorkItems.RunAsync(_connection, text, top, ct);
            var rows = new List<WorkItemRow>();
            foreach (var item in found.Items)
            {
                // Colours only from what the app has: a search is one request.
                var type = await _lists.States.PeekAsync(item.Type, ct);
                var states = type?.States ?? [];
                rows.Add(new WorkItemRow(item.Id, item.Type, item.Title, item.State, WorkItemRules.Status(WorkItemRules.CategoryOf(states, item.State)),
                    WorkItemRules.ColourOf(states, item.State)?.ToString(), type?.Color is { } colour ? App.Shared.Design.HexColour.Parse(colour)?.ToString() : null));
            }

            var hasMore = top < More && found.Total > found.Received;
            return new FoundInAzureDevOps(rows, WordsFor(found, rows.Count, hasMore), hasMore);
        });
    }

    private static string? WordsFor(FoundWorkItems found, int shown, bool hasMore) =>
        shown == 0 ? found.Note ?? "No work items found."
        : hasMore || found.Total <= found.Received ? null
        : string.Create(CultureInfo.InvariantCulture, $"The first {shown} of {found.Total} are shown.");

    private void LookHere()
    {
        var text = Text.Trim();
        var exact = Exact();
        var pullRequestsOnly = text.StartsWith('!');
        var workItemsOnly = text.StartsWith('#');
        var words = text.TrimStart('!', '#');
        if (words.Length == 0 || IsAddress)
        {
            OnThisPhone = [];
        }
        else
        {
            var pullRequests = (_lists.ToReview.Value ?? []).Concat(_lists.Created.Value ?? [])
                .DistinctBy(p => p.Id)
                .Where(p => !workItemsOnly && SprintFilterRules.TextMatches(words, p.Id, p.Title))
                .Select(p => new SearchHit(p, null));
            var workItems = _sprints.All().Concat(_lists.WorkItems.Value ?? [])
                .DistinctBy(w => w.Id)
                .Where(w => !pullRequestsOnly && SprintFilterRules.TextMatches(words, w.Id, w.Title))
                .Select(w => new SearchHit(null, w));
            OnThisPhone = [.. pullRequests.Concat(workItems).OrderBy(h => exact.Contains(h.Opens) ? 0 : 1).Take(MaxHeld)];
        }

        Straight = [.. exact
            .Where(s => !OnThisPhone.Any(h => h.Opens == s))
            .Select(s => new Straight(s switch
            {
                WorkItemScreen item => $"Open work item {Number(item.Id)}",
                PullRequestScreen pr => $"Open pull request !{Number(pr.Id)}",
                FileScreen file => $"Open a file of pull request !{Number(file.PullRequestId)}",
                _ => "Open the link",
            }, s))];
    }

    // !4821 is a pull request, #4120 a work item, and 4120 may be either: the work item first.
    private List<Screen> Exact()
    {
        var text = Text.Trim();
        if (IsAddress)
        {
            return _screenFor(new Uri(text)) is { } screen ? [screen] : [];
        }

        return ItemAddresses.IdOf(text.TrimStart('!', '#')) is not { } id ? []
            : text[0] switch
            {
                '!' => [new PullRequestScreen(id)],
                '#' => [new WorkItemScreen(id)],
                _ => [new WorkItemScreen(id), new PullRequestScreen(id)],
            };
    }

    private static string Number(int id) => id.ToString(CultureInfo.InvariantCulture);
}
