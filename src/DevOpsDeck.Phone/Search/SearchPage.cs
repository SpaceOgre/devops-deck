using System.Globalization;
using DevOpsDeck.App.Features.Search;
using DevOpsDeck.App.Features.Sprints;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Design.TextFind;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.Phone.Code;
using DevOpsDeck.Phone.Lists;
using DevOpsDeck.Phone.Sprints;
using DevOpsDeck.Phone.WorkItems;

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

/// <summary>What is searched in.</summary>
public enum SearchTab
{
    WorkItems,
    Code,
}

/// <summary>A file that the code search found.</summary>
/// <param name="Name">The file's name.</param>
/// <param name="Where"><c>orders-api, src/Orders.Api/Validation</c>, and the branch when it is not the default one.</param>
/// <param name="Line">The number of the line it was found in, or null when the answer does not name it.</param>
/// <param name="Code">That line, or null.</param>
/// <param name="Words">Where in <paramref name="Code"/> the searched words are.</param>
/// <param name="Opens">Its screen at the hit, or null: then <paramref name="Web"/>.</param>
/// <param name="Web">Its page in the browser, or null when it is in no Git repository.</param>
public sealed record CodeHit(string Name, string Where, string? Line, string? Code, IReadOnlyList<CharRange> Words, Screen? Opens, Uri? Web);

/// <summary>What the code search found.</summary>
/// <param name="Files">The files, in its order.</param>
/// <param name="Total">How many there are in all.</param>
/// <param name="Words">What to say under them, or instead of them; null when there is nothing to add.</param>
/// <param name="HasMore">A second request brings more.</param>
public sealed record CodeInAzureDevOps(IReadOnlyList<CodeHit> Files, int Total, string? Words, bool HasMore);

/// <summary>
/// The search. While the person types, only what the app holds in memory is looked through; Azure DevOps is asked by
/// <see cref="AskAsync"/> alone, one request each time, for what the chosen tab is about. The text is in this object and in that request, and nowhere else:
/// it is not stored, not logged, and not on the back stack.
/// <para>A search opened from a repository looks in that repository's code alone until <see cref="Widen"/>.</para>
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
    private readonly RepositoriesPage _repositories;
    private readonly Func<Uri, Screen?> _screenFor;
    private readonly TimeProvider _time;
    private IReadOnlyList<Straight> _straight = [];
    private bool _isClosed;

    // The text of a search that waits for the repositories to be read.
    private string? _namingFor;

    internal SearchPage(SearchScreen screen, ActiveConnection connection, PhoneLists lists, SprintsPage sprints, RepositoriesPage repositories, Func<Uri, Screen?> screenFor, TimeProvider time)
    {
        if (screen is { Repository: { } repository, Everywhere: false })
        {
            (Repository, Branch, Tab) = (repository, screen.Branch, SearchTab.Code);
        }
        else if (screen.Repository is not null)
        {
            // Widened from a repository: it was on the code, and comes back there after a restart.
            Tab = SearchTab.Code;
        }

        _connection = connection;
        _lists = lists;
        _sprints = sprints;
        _repositories = repositories;
        _screenFor = screenFor;
        _time = time;
        Found = new(ReadSubject.Search, time);
        Found.Changed += () => Changed?.Invoke();
        FoundCode = new(ReadSubject.CodeSearch, time);
        FoundCode.Changed += () => Changed?.Invoke();
        repositories.Changed += OnRepositories;
    }

    public event Action? Changed;

    public string Text { get; private set; } = string.Empty;

    /// <summary>What Azure DevOps answered for <see cref="Text"/>; nothing until it is asked.</summary>
    public Load<FoundInAzureDevOps> Found { get; }

    /// <summary>The same for its code.</summary>
    public Load<CodeInAzureDevOps> FoundCode { get; }

    public SearchTab Tab { get; private set; }

    /// <summary>The one repository whose code is searched; null for the search of everything.</summary>
    public Guid? Repository { get; private set; }

    /// <summary>
    /// Its name: the one of the repositories as read, and until then the one the phone kept; null when it is not known,
    /// or the repository is not among those read.
    /// </summary>
    public string? RepositoryName => Repository is not { } id ? null
        : _repositories.All.Value is { } all ? all.FirstOrDefault(r => r.Id == id)?.Name
        : _repositories.NameOf(id);

    /// <summary>The branch the person was looking at.</summary>
    public string? Branch { get; private set; }

    /// <summary>Its default branch, the one that is searched; null or empty while that is not known.</summary>
    public string? DefaultBranch => Repository is { } id ? _repositories.DefaultBranchOf(id) : null;

    /// <summary>Why the repositories, which the search needs, could not be read; else null.</summary>
    public Trouble? NameTrouble => Repository is null || _repositories.All is not { Value: null, IsReading: false } ? null : _repositories.Trouble;

    /// <summary>The person asked, and the repositories are read before the code is searched.</summary>
    public bool IsNaming => Repository is not null && _namingFor == SearchText.Searched(Text);

    /// <summary>The repositories were read and this one is not among them.</summary>
    public bool IsGone => Repository is not null && RepositoryName is null && _repositories.All is { Value: not null, IsReading: false };

    /// <summary>What the app holds that matches, exact numbers first.</summary>
    public IReadOnlyList<SearchHit> OnThisPhone { get; private set; } = [];

    /// <summary>The items a number or link names that the app does not hold; among code only a link's.</summary>
    public IReadOnlyList<Straight> Straight => Repository is null && GoesStraight ? _straight : [];

    /// <summary>Whether there is something to ask Azure DevOps for.</summary>
    // In one repository an address is text like any other: it may well stand in the code.
    public bool CanAsk => SearchText.Searched(Text).Length > 0 && (Repository is not null || !IsAddress);

    // Among code a number is something to look for.
    private bool GoesStraight => Tab == SearchTab.WorkItems || IsAddress;

    private bool IsAddress => Uri.TryCreate(Text.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";

    /// <summary>Another tab: no request, and what was found stays in both.</summary>
    public void Show(SearchTab tab)
    {
        if (Repository is null && tab != Tab)
        {
            Tab = tab;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Reads the repositories when they are not read yet (after a restart, say): the one searched may have been renamed or
    /// removed since the phone kept its name, and only they say which branch is its default one.
    /// </summary>
    public Task OpenAsync() => Repository is null || _repositories.All.Value is not null || _isClosed ? Task.CompletedTask : _repositories.OpenAsync();

    /// <summary>All repositories from here on: the text stays, and nothing is asked until the person asks.</summary>
    public void Widen()
    {
        if (Repository is null || _isClosed)
        {
            return;
        }

        (Repository, Branch) = (null, null);
        LookHere();
        FoundCode.Clear();
        Changed?.Invoke();
    }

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
        FoundCode.Clear();
        Found.Clear();
    }

    /// <summary>Enter: where a number or link goes, else null, and then Azure DevOps is to be asked.</summary>
    public Screen? Enter()
    {
        var straight = Repository is null && GoesStraight ? Exact() : [];
        return straight.Count == 0 ? null
            : OnThisPhone.Select(h => h.Opens).FirstOrDefault(straight.Contains) ?? straight[0];
    }

    /// <summary>Asks Azure DevOps, because the person asked for it.</summary>
    public Task AskAsync() => Tab == SearchTab.Code ? RunCodeAsync(First) : RunAsync(First);

    /// <summary>Asks once more, for more of them.</summary>
    public Task AskMoreAsync() => Tab == SearchTab.Code ? RunCodeAsync(More) : RunAsync(More);

    internal void Close()
    {
        _isClosed = true;
        _repositories.Changed -= OnRepositories;
        Text = string.Empty;
        Found.Stop();
        FoundCode.Stop();
        (OnThisPhone, _straight) = ([], []);
    }

    /// <summary>
    /// The state of a work item was changed. What a search finds is not read again: Azure DevOps' index follows a change only later,
    /// and would answer with the state from before.
    /// </summary>
    internal void Follow(ChangedState now)
    {
        Found.Outdate(f => f with { Rows = now.In(f.Rows) });
        LookHere();
        Changed?.Invoke();
    }

    private void OnRepositories()
    {
        if (Repository is not null)
        {
            Changed?.Invoke();
        }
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
            return new FoundInAzureDevOps(rows, WordsFor(found.Note ?? "No work items found.", found.Total, found.Received, rows.Count, hasMore), hasMore);
        });
    }

    private async Task RunCodeAsync(int top)
    {
        if (_isClosed || !CanAsk || FoundCode.IsReading || FoundCode.Trouble?.StopsReading(_time) == true)
        {
            return;
        }

        var text = SearchText.Searched(Text);
        var only = Repository;
        if (only is not null && _repositories.All.Value is null)
        {
            _namingFor = text;
            Changed?.Invoke();
            try
            {
                await OpenAsync();
            }
            finally
            {
                _namingFor = null;
                Changed?.Invoke();
            }

            // Not read, or typed or widened meanwhile: that is not what was asked for.
            if (_repositories.All.Value is null || _isClosed || Repository != only || text != SearchText.Searched(Text) || FoundCode.IsReading)
            {
                return;
            }
        }

        var name = RepositoryName;
        if (only is not null && name is null)
        {
            return;
        }

        await FoundCode.RunAsync(async ct =>
        {
            var found = await SearchCode.RunAsync(_connection, text, top, withSnippets: true, ct, name);
            var words = CodeWords.In(text);
            var hits = found.Files.Select(f => Hit(f, words, found.Files)).ToList();
            var hasMore = top < More && found.Total > found.Received;
            return new CodeInAzureDevOps(hits, found.Total, WordsFor(found.Note ?? "No code found. Azure DevOps searches the default branch, and others only when they are set up for it.",
                found.Total, found.Received, hits.Count, hasMore), hasMore);
        });
    }

    private CodeHit Hit(FoundFile file, IReadOnlyList<string> words, IReadOnlyList<FoundFile> all)
    {
        var id = file.Web is null ? null : file.RepositoryId ?? _repositories.IdOf(file.Repository);
        if (id is { } known)
        {
            _repositories.Found(known, file.Repository);
        }

        var match = file.Matches.FirstOrDefault(m => m is { Line: not null, Snippet: not null }) ?? (file.Matches is [var first, ..] ? first : null);
        var byDefault = id is { } of ? _repositories.DefaultBranchOf(of) : null;
        var branch = file.Branch ?? byDefault;

        // Only a branch that is not the default one is named. While the default one is not known, those are named that would
        // look the same otherwise: a repository's hits on more than one branch.
        var isOther = file.Branch is { } on && (byDefault is { Length: > 0 } ? on != byDefault
            : all.Any(f => f.Repository == file.Repository && f.Branch is { } other && other != on));
        var ending = isOther ? $", on {file.Branch}" : string.Empty;
        var (line, marked) = Near(match?.Snippet, words);

        var folder = CodePaths.Split(file.Path).Folder;
        return new CodeHit(
            file.Name,
            file.Web is null ? $"{file.Repository}: not a Git repository, so the app cannot open it" : folder.Length == 0 ? $"{file.Repository}{ending}" : $"{file.Repository}, {folder}{ending}",
            match?.Line?.ToString(CultureInfo.InvariantCulture),
            line,
            marked,
            id is { } repository && branch is { Length: > 0 } ? new CodeFileScreen(repository, branch, file.Path, match?.Line, match?.Offset) : null,
            file.Web);
    }

    // The line as a phone has room for it: when the first word is far in it, it begins a little before that word.
    private static (string? Line, IReadOnlyList<CharRange> Marked) Near(string? line, IReadOnlyList<string> words)
    {
        const int Far = 24;
        const int Before = 8;
        var marked = Marked(line);
        if (marked is not [var first, ..] || first.Start <= Far)
        {
            return (line, marked);
        }

        line = "\u2026" + line![(first.Start - Before)..];
        return (line, Marked(line));

        List<CharRange> Marked(string? text)
        {
            var places = new List<CharRange>();
            foreach (var word in text is null ? [] : words)
            {
                TextSearch.FindIn(text!, word, matchCase: false, places);
            }

            return Apart(places);
        }
    }

    // Two words may stand over each other ("order" in "orders"): each character is marked once.
    private static List<CharRange> Apart(List<CharRange> places)
    {
        var apart = new List<CharRange>();
        foreach (var place in places.OrderBy(p => p.Start).ThenByDescending(p => p.Length))
        {
            if (apart.Count == 0 || place.Start >= apart[^1].Start + apart[^1].Length)
            {
                apart.Add(place);
            }
        }

        return apart;
    }

    private static string? WordsFor(string none, int total, int received, int shown, bool hasMore) =>
        shown == 0 ? none
        : hasMore || total <= received ? null
        : string.Create(CultureInfo.InvariantCulture, $"The first {shown} of {total} are shown.");

    private void LookHere()
    {
        var text = Text.Trim();
        var exact = Exact();
        var pullRequestsOnly = text.StartsWith('!');
        var workItemsOnly = text.StartsWith('#');
        var words = text.TrimStart('!', '#');
        if (words.Length == 0 || IsAddress || Repository is not null)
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

        _straight = [.. exact
            .Where(s => !OnThisPhone.Any(h => h.Opens == s))
            .Select(s => new Straight(s switch
            {
                WorkItemScreen item => $"Open work item {Number(item.Id)}",
                PullRequestScreen pr => $"Open pull request !{Number(pr.Id)}",
                CodeFolderScreen code => $"Open {CodeName(code)}",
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

    private string CodeName(CodeFolderScreen code) =>
        CodePaths.Split(code.Path).Name is { Length: > 0 } name ? name : _repositories.NameOf(code.Repository) ?? "the repository";

    private static string Number(int id) => id.ToString(CultureInfo.InvariantCulture);
}
